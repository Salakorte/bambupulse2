using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BambuPulse.Infrastructure.Lan;

public sealed class LanProfileStore
{
    private readonly string path;

    public LanProfileStore(string directory) => path = Path.Combine(directory, "lan-profile.json");

    public LanProfile? Load()
    {
        if (!File.Exists(path)) return null;
        var profile = JsonSerializer.Deserialize<LanProfile>(File.ReadAllText(path));
        if (profile?.Endpoint is not { } endpoint ||
            !PrinterEndpoint.TryCreate(endpoint.Name, endpoint.Address, endpoint.Serial, endpoint.AllowControls, out _) ||
            !IsPin(profile.MqttPin) || profile.CameraPin is { } camera && !IsPin(camera))
            throw new InvalidDataException("Invalid LAN profile.");

        return profile;
    }

    public void Save(LanProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(profile));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public void Forget() => File.Delete(path);

    public static string Protect(string code)
    {
        var bytes = Encoding.UTF8.GetBytes(code);
        try { return Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string ReadCode(LanProfile profile)
    {
        var bytes = ProtectedData.Unprotect(Convert.FromBase64String(profile.ProtectedCode), null, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool IsPin(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
