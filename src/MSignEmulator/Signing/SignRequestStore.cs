using System.Collections.Concurrent;
using MSignEmulator.Contracts;

namespace MSignEmulator.Signing;

public sealed record StoredSignRequest(string Id, ClientSystem Owner, SignRequest Request, SignStatus Status);

/// <summary>Keeps sign requests in memory. The SQLite store replaces it together with the signing page.</summary>
public sealed class SignRequestStore
{
    private readonly ConcurrentDictionary<string, StoredSignRequest> _requests = new(StringComparer.OrdinalIgnoreCase);

    public StoredSignRequest Add(ClientSystem owner, SignRequest request)
    {
        var stored = new StoredSignRequest(Guid.NewGuid().ToString("N"), owner, request, SignStatus.Pending);
        _requests[stored.Id] = stored;
        return stored;
    }

    public StoredSignRequest? Find(string id) => _requests.GetValueOrDefault(id);
}
