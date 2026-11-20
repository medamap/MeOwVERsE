using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>One atomic JSON snapshot per session; a persistent exclusive lock serializes writers across processes.</summary>
public sealed class FileApiConversationStore(string directory) : IApiConversationStore
{
    public static bool IsValidId(string id) => id is not null && id.StartsWith("kk-api-", StringComparison.Ordinal) &&
        id.Length == 39 && Guid.TryParseExact(id[7..], "N", out var guid) && guid != Guid.Empty;

    private string PathFor(string id)
    {
        if (!IsValidId(id)) throw new InvalidDataException("Invalid API session ID.");
        return Path.Combine(Path.GetFullPath(directory), id + ".json");
    }

    public async Task<ApiConversation?> GetAsync(string logicalSessionId, CancellationToken cancellationToken = default)
    {
        var path = PathFor(logicalSessionId);
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<ApiConversation>(file, cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("Invalid conversation snapshot.");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public Task CreateAsync(ApiConversation conversation, CancellationToken cancellationToken = default) =>
        Write(conversation, null, cancellationToken);
    public Task SaveAsync(ApiConversation conversation, long expectedRevision, CancellationToken cancellationToken = default) =>
        Write(conversation, expectedRevision, cancellationToken);

    private async Task Write(ApiConversation conversation, long? expected, CancellationToken token)
    {
        var path = PathFor(conversation.LogicalSessionId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Never delete the lock inode. Contention fails explicitly instead of racing a CAS.
        using var owner = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var previous = await GetAsync(conversation.LogicalSessionId, token);
        if (expected is null ? previous is not null || conversation.Revision != 0 :
            previous is null || previous.LogicalSessionId != conversation.LogicalSessionId || previous.Revision != expected || conversation.Revision != expected ||
            previous.ActorId != conversation.ActorId || previous.EndpointReference != conversation.EndpointReference ||
            previous.EndpointIdentity != conversation.EndpointIdentity || previous.Model != conversation.Model)
            throw new InvalidOperationException("api_conversation_conflict");
        var next = expected is null ? conversation : conversation with { Revision = checked(expected.Value + 1) };
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(file, next, cancellationToken: token);
                await file.FlushAsync(token);
                file.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: expected is not null);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
