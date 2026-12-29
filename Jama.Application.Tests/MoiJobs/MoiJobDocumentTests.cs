using Jama.Application.Jobs;
using System.Text;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.MoiJobs;
using Jama.Domain.Entities;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.MoiJobs;

/// <summary>Files the MOI admin attaches to a job for the technician: stored compressed, opened as the original, and
/// only by the MOI admins and the technician the job is assigned to.</summary>
public class MoiJobDocumentTests
{
    private sealed class FakeUser(Guid id, params string[] permissions) : ICurrentUser
    {
        public Guid UserId { get; } = id;
        public string DisplayName => "Tester";
        public string? Role => null;
        public bool Has(string permission) => permissions.Contains(permission);
        public bool IsSuperAdmin => false;
    }

    private sealed class MemoryStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public async Task<string> SaveAsync(Stream content, string key, CancellationToken ct)
        {
            using var copy = new MemoryStream(); await content.CopyToAsync(copy, ct); Files[key] = copy.ToArray(); return key;
        }
        public Task<Stream?> OpenReadAsync(string key, CancellationToken ct) =>
            Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);
        public Task DeleteAsync(string key, CancellationToken ct) { Files.Remove(key); return Task.CompletedTask; }
    }

    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly Guid Technician = Guid.NewGuid();
    private static readonly Guid OtherTechnician = Guid.NewGuid();

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n" + string.Concat(Enumerable.Repeat("CCTV DRAWING ", 500)));

    private static async Task<(ApplicationDbContext Context, MoiJob Job)> SeedAsync()
    {
        var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"moidocs-{Guid.NewGuid()}").Options);
        var job = new MoiJob { Id = Guid.NewGuid(), JobNumber = "MOJ-00001", CustomerName = "C", AssignedToId = Technician };
        context.MoiJobs.Add(job);
        await context.SaveChangesAsync();
        return (context, job);
    }

    private static AddMoiJobDocumentCommand Upload(Guid jobId, byte[] bytes, string name) =>
        new() { JobId = jobId, FileName = name, ContentType = "application/pdf", Size = bytes.Length, Content = new MemoryStream(bytes) };

    [Fact]
    public async Task A_file_is_stored_compressed_and_opens_as_the_original()
    {
        var (context, job) = await SeedAsync();
        var storage = new MemoryStorage();
        var added = await new AddMoiJobDocumentCommandHandler(context, storage, new FakeUser(Admin, Permissions.MoiJobManage), TimeProvider.System)
            .Handle(Upload(job.Id, Pdf, "Site plan.pdf"), default);

        Assert.True(added.Succeeded);
        var stored = Assert.Single(storage.Files);
        Assert.EndsWith(".pdf.gz", stored.Key);
        Assert.True(stored.Value.Length < Pdf.Length);

        var opened = await new GetMoiJobDocumentQueryHandler(context, storage, new FakeUser(Technician, Permissions.MoiJobWork))
            .Handle(new GetMoiJobDocumentQuery(added.Data!.Id), default);
        Assert.True(opened.Succeeded);
        using var back = new MemoryStream();
        await opened.Data!.Content.CopyToAsync(back);
        Assert.Equal(Pdf, back.ToArray());
        Assert.Equal("Site plan.pdf", opened.Data.FileName);
    }

    [Fact]
    public async Task Another_technician_cannot_open_the_file()
    {
        var (context, job) = await SeedAsync();
        var storage = new MemoryStorage();
        var added = await new AddMoiJobDocumentCommandHandler(context, storage, new FakeUser(Admin, Permissions.MoiJobManage), TimeProvider.System)
            .Handle(Upload(job.Id, Pdf, "BOQ.pdf"), default);

        var opened = await new GetMoiJobDocumentQueryHandler(context, storage, new FakeUser(OtherTechnician, Permissions.MoiJobWork))
            .Handle(new GetMoiJobDocumentQuery(added.Data!.Id), default);
        Assert.False(opened.Succeeded);
    }

    [Fact]
    public async Task A_file_whose_content_does_not_match_its_name_is_refused()
    {
        var (context, job) = await SeedAsync();
        var result = await new AddMoiJobDocumentCommandHandler(context, new MemoryStorage(), new FakeUser(Admin, Permissions.MoiJobManage), TimeProvider.System)
            .Handle(Upload(job.Id, Encoding.ASCII.GetBytes("not a pdf at all"), "fake.pdf"), default);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Removing_a_file_deletes_it_from_storage()
    {
        var (context, job) = await SeedAsync();
        var storage = new MemoryStorage();
        var actor = new FakeUser(Admin, Permissions.MoiJobManage);
        var added = await new AddMoiJobDocumentCommandHandler(context, storage, actor, TimeProvider.System)
            .Handle(Upload(job.Id, Pdf, "Storage calculation.pdf"), default);

        var removed = await new DeleteMoiJobDocumentCommandHandler(context, storage, actor, TimeProvider.System)
            .Handle(new DeleteMoiJobDocumentCommand(added.Data!.Id), default);
        Assert.True(removed.Succeeded);
        Assert.Empty(storage.Files);
        Assert.Empty(context.MoiJobDocuments);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Sent")]
    [InlineData("Closed")]
    public async Task The_technician_still_opens_the_files_after_the_job_is_finished(string status)
    {
        var (context, job) = await SeedAsync();
        var storage = new MemoryStorage();
        var added = await new AddMoiJobDocumentCommandHandler(context, storage, new FakeUser(Admin, Permissions.MoiJobManage), TimeProvider.System)
            .Handle(Upload(job.Id, Pdf, "Drawing.pdf"), default);
        job.Status = status;
        await context.SaveChangesAsync();

        var opened = await new GetMoiJobDocumentQueryHandler(context, storage, new FakeUser(Technician, Permissions.MoiJobWork))
            .Handle(new GetMoiJobDocumentQuery(added.Data!.Id), default);
        Assert.True(opened.Succeeded);
    }
}
