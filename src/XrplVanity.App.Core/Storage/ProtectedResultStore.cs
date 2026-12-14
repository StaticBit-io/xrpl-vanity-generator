using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using XrplVanity.App.Core.Localization;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Core.Storage;

/// <summary>
/// The only file that holds seeds. A UTF-8 JSON array sealed by an <see cref="IBlobProtector"/>
/// (DPAPI on Windows, a Keychain-held key on macOS); rewritten as a whole on every change
/// (histories are small). A file that cannot be unprotected or parsed makes the store read-only for
/// the process lifetime rather than letting a later append overwrite what might still be recoverable.
/// </summary>
public class ProtectedResultStore : IResultStore
{
    private readonly IBlobProtector _protector;
    private readonly string _path;
    private readonly object _gate = new();
    private List<StoredResult>? _cache;

    public ProtectedResultStore(string folder, IBlobProtector protector)
    {
        _protector = protector;
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "results.dat");
    }

    public bool IsReadOnly { get; private set; }
    public UiText? ReadOnlyReason { get; private set; }

    /// <summary>The English technical text of <see cref="ReadOnlyReason"/> for exceptions, which are not UI.</summary>
    private string? _readOnlyMessage;

    public IReadOnlyList<StoredResult> LoadAll()
    {
        lock (_gate)
        {
            return EnsureLoaded().ToArray();
        }
    }

    public void Append(StoredResult result)
    {
        lock (_gate)
        {
            List<StoredResult> current = EnsureLoaded();
            ThrowIfReadOnly();
            List<StoredResult> updated = new(current) { result };
            Write(updated);
            _cache = updated;
        }
    }

    /// <summary>One encrypt-and-rewrite for the whole batch, not one per result.</summary>
    public void AppendRange(IEnumerable<StoredResult> results)
    {
        List<StoredResult> batch = results.ToList();
        if (batch.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            List<StoredResult> current = EnsureLoaded();
            ThrowIfReadOnly();
            List<StoredResult> updated = new(current.Count + batch.Count);
            updated.AddRange(current);
            updated.AddRange(batch);
            Write(updated);
            _cache = updated;
        }
    }

    public void Delete(string address)
    {
        lock (_gate)
        {
            List<StoredResult> current = EnsureLoaded();
            ThrowIfReadOnly();
            List<StoredResult> updated = current.Where(r => !string.Equals(r.Address, address, StringComparison.Ordinal)).ToList();
            Write(updated);
            _cache = updated;
        }
    }

    public void DeleteMany(IEnumerable<string> addresses)
    {
        HashSet<string> doomed = new(addresses, StringComparer.Ordinal);
        lock (_gate)
        {
            List<StoredResult> current = EnsureLoaded();
            ThrowIfReadOnly();
            if (doomed.Count == 0)
            {
                return;
            }

            List<StoredResult> updated = current.Where(r => !doomed.Contains(r.Address)).ToList();
            Write(updated);
            _cache = updated;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            EnsureLoaded();
            ThrowIfReadOnly();
            List<StoredResult> updated = new List<StoredResult>();
            Write(updated);
            _cache = updated;
        }
    }

    private List<StoredResult> EnsureLoaded()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        if (!File.Exists(_path))
        {
            _cache = new List<StoredResult>();
            return _cache;
        }

        try
        {
            byte[] plain = _protector.Unprotect(File.ReadAllBytes(_path));
            _cache = JsonSerializer.Deserialize<List<StoredResult>>(plain) ?? new List<StoredResult>();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            IsReadOnly = true;
            ReadOnlyReason = UiText.Of(HistoryText.ResultsCouldNotBeRead, ("detail", ex.Message));
            _readOnlyMessage = $"results.dat could not be read: {ex.Message}";
            _cache = new List<StoredResult>();
        }

        return _cache;
    }

    private void ThrowIfReadOnly()
    {
        if (IsReadOnly)
        {
            throw new InvalidOperationException(_readOnlyMessage);
        }
    }

    private void Write(List<StoredResult> all)
    {
        try
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(all);
            byte[] protectedBytes = _protector.Protect(plain);
            string temp = _path + ".tmp";
            File.WriteAllBytes(temp, protectedBytes);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            IsReadOnly = true;
            ReadOnlyReason = UiText.Of(HistoryText.ResultsCouldNotBeWritten, ("detail", ex.Message));
            _readOnlyMessage = $"results.dat could not be written: {ex.Message}";
            throw new InvalidOperationException(_readOnlyMessage, ex);
        }
    }
}
