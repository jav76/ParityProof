using System;
using System.IO;
using System.Text;
using System.Text.Json;
using ParityProof.Core.Logging;
using Serilog;

namespace ParityProof.App.Preferences;

/// <summary>
/// Reads and writes the preferences file. A problem with the file is logged and never thrown.
/// </summary>
internal sealed class PreferencesStore
{
    public const string FILE_NAME = "preferences.json";

    // Increase it when a saved value gets another meaning, so that Load can tell old files apart.
    private const int CURRENT_VERSION = 1;

    private static readonly ILogger _logger = AppLogger.ForContext<PreferencesStore>();

    private readonly string _filePath;
    private string? _storedText;

    public PreferencesStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppPreferences Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AppPreferences();
            }

            AppPreferences preferences =
                JsonSerializer.Deserialize(ReadText(), PreferencesJsonContext.Default.AppPreferences) ??
                throw new JsonException("The file has no content.");
            _storedText = ToText(preferences);
            return preferences;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the preferences in {FilePath}. Starting with the defaults", _filePath);
            SetAside();
            return new AppPreferences();
        }
    }

    /// <summary>
    /// Does nothing if this instance already stored the same values, so that an instance without changes does not
    /// overwrite those of another one.
    /// </summary>
    public void Save(AppPreferences preferences)
    {
        string text = ToText(preferences with
        {
            Version = Math.Max(preferences.Version ?? CURRENT_VERSION, CURRENT_VERSION),
        });
        if (text == _storedText)
        {
            return;
        }

        // Another running instance can save at the same time.
        string tempPath = $"{_filePath}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            using (FileStream stream = File.Create(tempPath))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            _storedText = text;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not save the preferences to {FilePath}", _filePath);
            DeleteTempFile(tempPath);
        }
    }

    // Sharing everything lets another instance replace the file while this one reads it.
    private string ReadText()
    {
        using FileStream stream = new(
            _filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static string ToText(AppPreferences preferences) =>
        JsonSerializer.Serialize(preferences, PreferencesJsonContext.Default.AppPreferences);

    private void SetAside()
    {
        string asidePath = Path.ChangeExtension(_filePath, ".damaged.json");
        try
        {
            File.Move(_filePath, asidePath, overwrite: true);
            _logger.Warning("Kept the unreadable preferences as {FilePath}", asidePath);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not keep a copy of the unreadable preferences in {FilePath}", _filePath);
        }
    }

    private static void DeleteTempFile(string tempPath)
    {
        try
        {
            File.Delete(tempPath);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not delete {FilePath}", tempPath);
        }
    }
}
