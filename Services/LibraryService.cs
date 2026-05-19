using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Edgy.Models;

namespace Edgy.Services;

// Stores the user library (likes + playlists) as a single file on disk,
// encrypted at rest with the Windows DPAPI bound to the current user
// account. No password prompt; the data is unreadable for other users
// and unusable if copied to another machine.
public class LibraryService
{
    private readonly string _path;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Edgy.Library.v1");

    public LibraryService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Edgy");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "library.dat");
    }

    public LibraryData Load()
    {
        try
        {
            if (!File.Exists(_path)) return new LibraryData();
            var cipher = File.ReadAllBytes(_path);
            var plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plain);
            return JsonConvert.DeserializeObject<LibraryData>(json) ?? new LibraryData();
        }
        catch
        {
            // Corrupt / unreadable (e.g. copied from another account) → start fresh.
            return new LibraryData();
        }
    }

    public void Save(LibraryData data)
    {
        try
        {
            var json = JsonConvert.SerializeObject(data);
            var plain = Encoding.UTF8.GetBytes(json);
            var cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

            // Write to a temp file then swap, so a crash mid-write can't
            // leave a truncated (unrecoverable) library file.
            var tmp = _path + ".tmp";
            File.WriteAllBytes(tmp, cipher);
            File.Copy(tmp, _path, true);
            File.Delete(tmp);
        }
        catch { }
    }
}
