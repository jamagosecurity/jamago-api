using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Jama.Application.Common.Interfaces;
using Jama.Application.SiteVisits;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jama.Infrastructure.Background;

/// <summary>Where Whisper (whisper.cpp) and ffmpeg live on this server. Missing files switch voice-to-text off.</summary>
public sealed class TranscriptionSettings
{
    public const string SectionName = "Transcription";
    public string WhisperCli { get; set; } = "/usr/local/bin/whisper-cli";
    /// <summary>Whisper "small": about 5x faster than large-v3-turbo on this server's CPU, same words in English and Arabic.</summary>
    public string Model { get; set; } = "/opt/whisper/ggml-small-q5_1.bin";
    public string Ffmpeg { get; set; } = "/usr/bin/ffmpeg";
    /// <summary>"auto" works out English or Arabic by itself.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>CPU threads for one recording. Left at 0, it uses all but one core so the website stays quick.</summary>
    public int Threads { get; set; }
}

/// <summary>
/// Writes voice notes out as text on this server, one at a time, in its own queue so a long recording never holds up
/// the emails in the shared one. The recording is never changed. Notes still "Pending" when the app stopped are
/// picked up again on start.
/// </summary>
public sealed partial class SiteVisitTranscriber(
    IServiceScopeFactory scopes, IOptions<TranscriptionSettings> options, ILogger<SiteVisitTranscriber> logger)
    : BackgroundService, ISiteVisitTranscriber
{
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>();
    private readonly TranscriptionSettings _settings = options.Value;

    public bool Enabled =>
        File.Exists(_settings.WhisperCli) && File.Exists(_settings.Model) && File.Exists(_settings.Ffmpeg);

    public void Enqueue(Guid mediaId) => _queue.Writer.TryWrite(mediaId);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        if (!Enabled)
        {
            logger.LogInformation("Voice-to-text is off: whisper-cli, its model or ffmpeg is not installed.");
        }
        else
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                var waiting = await db.SiteVisitMedia.Where(m => m.TranscriptStatus == "Pending")
                    .OrderBy(m => m.CreatedAt).Select(m => m.Id).ToListAsync(stoppingToken);
                foreach (var id in waiting) Enqueue(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not reload voice notes waiting for text.");
            }
        }

        await foreach (var id in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try { await RunAsync(id, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex) { logger.LogWarning(ex, "Voice-to-text failed for {MediaId}.", id); await MarkAsync(id, "Failed", null, stoppingToken); }
        }
    }

    /// <summary>
    /// Whisper always works on a 30-second window. For a short note it only needs to look at the part that holds
    /// sound, which makes it roughly twice as fast. 16 kHz mono 16-bit = 32,000 bytes a second; Whisper uses 50 audio
    /// frames a second, plus a margin so the last word is never cut. Notes of 25 s or more use the full window.
    /// </summary>
    internal static int? AudioContextFor(long wavBytes)
    {
        var seconds = Math.Max(0, wavBytes - 44) / 32000.0;
        if (seconds >= 25) return null;
        var frames = (int)Math.Ceiling(seconds * 50) + 128;
        return Math.Clamp((frames + 63) / 64 * 64, 256, 1500);
    }

    private async Task RunAsync(Guid mediaId, CancellationToken ct)
    {
        string storageKey;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var media = await db.SiteVisitMedia.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaId, ct);
            if (media is null || media.Kind != "Voice" || media.TranscriptStatus != "Pending") return;
            storageKey = media.StorageKey;
        }

        var work = Path.Combine(Path.GetTempPath(), "jamago-voice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var input = Path.Combine(work, "in" + Path.GetExtension(storageKey));
            var wav = Path.Combine(work, "in.wav");
            using (var scope = scopes.CreateScope())
            {
                var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                await using var source = await storage.OpenReadAsync(storageKey, ct)
                    ?? throw new FileNotFoundException("The recording is missing from storage.", storageKey);
                await using var file = File.Create(input);
                await source.CopyToAsync(file, ct);
            }

            // Whisper reads 16 kHz mono WAV; phones send WebM/Opus or M4A.
            await RunProcessAsync(_settings.Ffmpeg,
                ["-nostdin", "-loglevel", "error", "-y", "-i", input, "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", wav],
                TimeSpan.FromMinutes(2), ct);

            var threads = _settings.Threads > 0 ? _settings.Threads : Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
            List<string> args = ["-m", _settings.Model, "-f", wav, "-l", _settings.Language, "-t", threads.ToString(), "-nt", "-np"];
            var audioCtx = AudioContextFor(new FileInfo(wav).Length);
            if (audioCtx is { } ctx) args.AddRange(["-ac", ctx.ToString()]);
            var started = Stopwatch.StartNew();
            var output = await RunProcessAsync(_settings.WhisperCli, args, TimeSpan.FromMinutes(45), ct);
            var text = Clean(output);
            logger.LogInformation("Voice note {MediaId} written out in {Seconds:0.0}s ({Chars} characters).",
                mediaId, started.Elapsed.TotalSeconds, text?.Length ?? 0);
            await MarkAsync(mediaId, "Done", text, ct);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* temp folder; the OS clears it eventually */ }
        }
    }

    /// <summary>Saves the result, unless someone typed the text by hand meanwhile (the status is then no longer Pending).</summary>
    private async Task MarkAsync(Guid mediaId, string status, string? text, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        var media = await db.SiteVisitMedia.FirstOrDefaultAsync(m => m.Id == mediaId, ct);
        if (media is null || media.TranscriptStatus != "Pending") return;
        media.TranscriptStatus = status;
        if (status == "Done") media.Transcript = text;
        media.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Whisper marks silence and noise as [BLANK_AUDIO], (music) and the like; those are not words.</summary>
    internal static string? Clean(string output)
    {
        var text = NoiseTags().Replace(output, " ");
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length > 8000) text = text[..8000];
        return text.Length == 0 ? null : text;
    }

    private static async Task<string> RunProcessAsync(string file, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var info = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {file}.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(file)} exited with {process.ExitCode}: {(await stderr).Trim()[..Math.Min(400, (await stderr).Trim().Length)]}");
        return await stdout;
    }

    [GeneratedRegex(@"\[[^\]]{1,40}\]|\((?:music|applause|laughter|silence|noise|inaudible)[^)]{0,20}\)", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseTags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
