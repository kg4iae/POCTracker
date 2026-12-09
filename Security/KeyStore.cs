using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using POCTracker.Data;

namespace POCTracker.Security;

public class KeyEntry
{
    public string Username { get; set; } = "";
    public string Role { get; set; } = "Admin";
    public int Iterations { get; set; } = 200_000;
    public string Salt { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string Wrapped { get; set; } = "";
    public string Tag { get; set; } = "";
    public string PwdHash { get; set; } = "";
    public string Created { get; set; } = "";
}

/// <summary>The database key, wrapped with the one-time recovery code. No password is needed for it.</summary>
public class RecoveryEntry
{
    public int Iterations { get; set; } = 200_000;
    public string Salt { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string Wrapped { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Created { get; set; } = "";
}

public class KeyFile
{
    public List<KeyEntry> Users { get; set; } = new();
    public RecoveryEntry? Recovery { get; set; }
}

/// <summary>
/// Holds the random database key, wrapped with each user's password.
/// A wrong password cannot unwrap the key, so it cannot open the database.
/// </summary>
public static class KeyStore
{
    public static bool Exists => File.Exists(AppPaths.KeyFile);

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static KeyFile Load()
    {
        if (!Exists) return new KeyFile();
        try
        {
            return JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(AppPaths.KeyFile), JsonOpts) ?? new KeyFile();
        }
        catch
        {
            return new KeyFile();
        }
    }

    private static void Save(KeyFile file) =>
        File.WriteAllText(AppPaths.KeyFile, JsonSerializer.Serialize(file, JsonOpts));

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Aad(KeyEntry e) => Encoding.UTF8.GetBytes(e.Username.ToLowerInvariant());

    public static KeyEntry CreateFirstUser(string username, string password, out string dbKeyHex,
        out string recoveryCode)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        dbKeyHex = Convert.ToHexString(key);
        recoveryCode = NewRecoveryCode();
        var entry = MakeEntry(username, "Admin", password, key);
        var file = new KeyFile();
        file.Users.Add(entry);
        file.Recovery = MakeRecovery(recoveryCode, key);
        Save(file);
        return entry;
    }

    // ---------- recovery code ----------

    /// <summary>25 letters and digits in five groups. The letters I, O, 0 and 1 are left out on purpose.</summary>
    public static string NewRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[25];
        for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        var text = new string(chars);
        return string.Join("-", Enumerable.Range(0, 5).Select(i => text.Substring(i * 5, 5)));
    }

    /// <summary>Caps, and removes spaces and dashes, so a typed code is accepted in any style.</summary>
    public static string NormalizeCode(string code) =>
        new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static RecoveryEntry MakeRecovery(string code, byte[] dbKey)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var derived = Derive(NormalizeCode(code), salt, 200_000);
        var cipher = new byte[dbKey.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(derived, 16))
            aes.Encrypt(nonce, dbKey, cipher, tag, Encoding.UTF8.GetBytes("recovery"));

        return new RecoveryEntry
        {
            Iterations = 200_000,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Wrapped = Convert.ToBase64String(cipher),
            Tag = Convert.ToBase64String(tag),
            Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };
    }

    public static bool HasRecovery => Load().Recovery != null;

    /// <summary>Returns the database key in hex, or null when the recovery code is wrong.</summary>
    public static string? UnlockWithRecovery(string code)
    {
        LastError = "";
        var rec = Load().Recovery;
        if (rec == null)
        {
            LastError = "No recovery code is stored for this data folder.";
            return null;
        }
        if (NormalizeCode(code).Length == 0) return null;

        try
        {
            var derived = Derive(NormalizeCode(code), Convert.FromBase64String(rec.Salt), rec.Iterations);
            var key = new byte[Convert.FromBase64String(rec.Wrapped).Length];
            using (var aes = new AesGcm(derived, 16))
            {
                aes.Decrypt(Convert.FromBase64String(rec.Nonce), Convert.FromBase64String(rec.Wrapped),
                    Convert.FromBase64String(rec.Tag), key, Encoding.UTF8.GetBytes("recovery"));
            }
            return Convert.ToHexString(key);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            LastError = "The recovery code is not correct.";
            return null;
        }
    }

    /// <summary>Sets a new password for one user with the recovery code. The code itself does not change.</summary>
    public static bool ResetPasswordWithRecovery(string code, string username, string newPassword, out string error)
    {
        error = "";
        var hex = UnlockWithRecovery(code);
        if (hex == null)
        {
            error = LastError.Length == 0 ? "The recovery code is not correct." : LastError;
            return false;
        }

        var file = Load();
        var existing = file.Users.FirstOrDefault(u =>
            string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            error = "There is no user with that name in this data folder.";
            return false;
        }

        var fresh = MakeEntry(existing.Username, existing.Role, newPassword, Convert.FromHexString(hex));
        fresh.Created = existing.Created;
        file.Users.Remove(existing);
        file.Users.Add(fresh);
        Save(file);
        return true;
    }

    /// <summary>Writes a new recovery code for the current database key. The old code stops working.</summary>
    public static string? ResetRecoveryCode(string dbKeyHex)
    {
        if (dbKeyHex.Length == 0) return null;
        var code = NewRecoveryCode();
        var file = Load();
        file.Recovery = MakeRecovery(code, Convert.FromHexString(dbKeyHex));
        Save(file);
        return code;
    }

    // ---------- more users ----------

    public static bool AddUser(string username, string role, string password, string dbKeyHex, out string error)
    {
        error = "";
        var name = username.Trim();
        if (name.Length < 2)
        {
            error = "Use at least 2 characters for the user name.";
            return false;
        }
        if (password.Length < 8)
        {
            error = "Use at least 8 characters for the password.";
            return false;
        }

        var file = Load();
        if (file.Users.Any(u => string.Equals(u.Username, name, StringComparison.OrdinalIgnoreCase)))
        {
            error = "This user name is already used.";
            return false;
        }

        file.Users.Add(MakeEntry(name, role, password, Convert.FromHexString(dbKeyHex)));
        Save(file);
        return true;
    }

    public static List<KeyEntry> ListUsers() => Load().Users;

    private static KeyEntry MakeEntry(string username, string role, string password, byte[] dbKey)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var derived = Derive(password, salt, 200_000);
        var cipher = new byte[dbKey.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(derived, 16))
            aes.Encrypt(nonce, dbKey, cipher, tag, Encoding.UTF8.GetBytes(username.ToLowerInvariant()));

        var hashSalt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), hashSalt, 100_000, HashAlgorithmName.SHA256, 32);

        return new KeyEntry
        {
            Username = username,
            Role = role,
            Iterations = 200_000,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Wrapped = Convert.ToBase64String(cipher),
            Tag = Convert.ToBase64String(tag),
            PwdHash = "pbkdf2$100000$" + Convert.ToBase64String(hashSalt) + "$" + Convert.ToBase64String(hash),
            Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };
    }

    public static string LastError { get; private set; } = "";

    /// <summary>Returns the database key in hex, or null when the user name or password is wrong.</summary>
    public static string? Unlock(string username, string password)
    {
        LastError = "";
        var entry = Load().Users.FirstOrDefault(u =>
            string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;

        try
        {
            var derived = Derive(password, Convert.FromBase64String(entry.Salt), entry.Iterations);
            var key = new byte[Convert.FromBase64String(entry.Wrapped).Length];
            using (var aes = new AesGcm(derived, 16))
            {
                aes.Decrypt(
                    Convert.FromBase64String(entry.Nonce),
                    Convert.FromBase64String(entry.Wrapped),
                    Convert.FromBase64String(entry.Tag),
                    key,
                    Aad(entry));
            }
            return Convert.ToHexString(key);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    public static string RoleOf(string username) =>
        Load().Users.FirstOrDefault(u =>
            string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase))?.Role ?? "Staff";

    public static bool ChangePassword(string username, string oldPassword, string newPassword)
    {
        var hex = Unlock(username, oldPassword);
        if (hex == null) return false;

        var file = Load();
        var existing = file.Users.FirstOrDefault(u =>
            string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (existing == null) return false;

        var fresh = MakeEntry(existing.Username, existing.Role, newPassword, Convert.FromHexString(hex));
        fresh.Created = existing.Created;
        file.Users.Remove(existing);
        file.Users.Add(fresh);
        Save(file);
        return true;
    }
}
