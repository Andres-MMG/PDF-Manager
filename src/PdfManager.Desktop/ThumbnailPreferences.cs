using System.Text.Json;

namespace PdfManager.Desktop;

internal static class ThumbnailPreferences
{
    public const int Minimum = 70;
    public const int Maximum = 180;
    public const int Default = 100;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PdfManager", "thumbnails.json");

    public static int Read()
    {
        try
        {
            var value = JsonSerializer.Deserialize<int>(File.ReadAllText(SettingsPath));
            return value is >= Minimum and <= Maximum ? value : Default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return Default;
        }
    }

    public static void Save(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, Minimum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Maximum);
        var path = SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
