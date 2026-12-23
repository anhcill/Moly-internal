using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed record TodayNote(string Text, DateTime? FollowUp, DateTime? ContactedAtUtc = null);

internal sealed class TodayNoteStore(Guid company, Guid actor, string? folder = null)
{
    private readonly string _path = Path.Combine(folder ?? Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Moly", "Today", $"{company:N}-{actor:N}.dat");
    private readonly byte[] _entropy = company.ToByteArray().Concat(actor.ToByteArray()).ToArray();

    public Dictionary<Guid, TodayNote> Load()
    {
        if (actor == Guid.Empty || company == Guid.Empty) throw new UnauthorizedAccessException();
        if (!File.Exists(_path)) return [];
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(_path), _entropy, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<Dictionary<Guid, TodayNote>>(bytes) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Save(Guid id, TodayNote note)
    {
        var notes = Load();
        if (string.IsNullOrWhiteSpace(note.Text) && note.FollowUp is null && note.ContactedAtUtc is null) notes.Remove(id);
        else notes[id] = note;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(notes);
        var temp = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllBytes(temp, ProtectedData.Protect(bytes, _entropy, DataProtectionScope.CurrentUser));
            File.Move(temp, _path, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
