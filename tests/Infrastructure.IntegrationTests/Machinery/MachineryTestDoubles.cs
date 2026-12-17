using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Machinery;

// Test doubles shared by the machinery connector tests (John Deere, CNH FieldOps).

/// <summary>In-memory media storage that keeps imported objects so staged task files can be read back.</summary>
internal sealed class FakeStorage : IMediaStorage
{
    public Dictionary<string, byte[]> Objects { get; } = [];

    public async Task<string> PutImportAsync(Guid tenantId, Guid importId, string contentType, Stream content, long byteSize,
        CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        string key = $"imports/{tenantId:N}/{importId:N}";
        Objects[key] = copy.ToArray();
        return key;
    }

    public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(Objects[objectKey], writable: false));

    public Task<long> AppendChunkAsync(Guid tenantId, Guid uploadId, long expectedOffset, Stream content, long maximumChunkBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<MediaInspection> InspectPendingAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Stream> OpenPendingReadAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<string> CommitAsync(Guid tenantId, Guid uploadId, Guid evidenceId, string contentType, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<string> PutExportAsync(Guid tenantId, Guid exportId, string category, string fileExtension, string contentType, Stream content, long byteSize, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<string> PutDerivedAsync(Guid tenantId, Guid assetId, string fileExtension, string contentType, Stream content, long byteSize, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task DeleteDerivedAsync(Guid tenantId, string objectKey, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task DeletePendingAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>A resolved tenant for in-memory database tests.</summary>
internal sealed class TestTenantContext(Guid tenantId) : ITenantContext
{
    public Guid TenantId { get; } = tenantId;
    public bool IsResolved => true;
}
