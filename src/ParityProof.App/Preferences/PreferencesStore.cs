using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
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

    private const int LOAD_ATTEMPTS = 5;

    private static readonly TimeSpan _loadRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly ILogger _logger = AppLogger.ForContext<PreferencesStore>();

    private readonly string _filePath;
    private AppPreferences _unsaved = new();

    public PreferencesStore(string filePath)
    {
        _filePath = filePath;
    }

    /// <summary>
    /// Returns the saved values. A backup or virus scanner can have the file open for a moment, so this tries again for
    /// a fifth of a second before it returns no values.
    /// </summary>
    public AppPreferences Load()
    {
        AppPreferences? preferences = ReadFile();
        for (int attempt = 1; preferences is null && attempt < LOAD_ATTEMPTS; attempt++)
        {
            Thread.Sleep(_loadRetryDelay);
            preferences = ReadFile();
        }

        return preferences ?? new AppPreferences();
    }

    /// <summary>
    /// Stores the given values. The file keeps all its other values, which can come from another running instance or
    /// from a newer version of the app. Changes that cannot be stored are stored with the next ones.
    /// </summary>
    public void Save(AppPreferences changes)
    {
        _unsaved = _unsaved.With(changes);
        if (_unsaved == new AppPreferences() || ReadFile() is not { } stored)
        {
            return;
        }

        // Another running instance can save at the same time.
        string tempPath = $"{_filePath}.{Environment.ProcessId}.tmp";
        try
        {
            string text = JsonSerializer.Serialize(
                stored.With(_unsaved).WithoutRemovedBackups() with { Version = Math.Max(stored.Version ?? CURRENT_VERSION, CURRENT_VERSION) },
                PreferencesJsonContext.Default.AppPreferences);
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            using (FileStream stream = File.Create(tempPath))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            _unsaved = new AppPreferences();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not save the preferences to {FilePath}", _filePath);
            DeleteTempFile(tempPath);
        }
    }

    // Null means that the file cannot be read now, for example because another program has it open. Its content can
    // still be good, so it must not be replaced.
    private AppPreferences? ReadFile()
    {
        string text;
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AppPreferences();
            }

            text = ReadText();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not open the preferences in {FilePath}. The file stays as it is", _filePath);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(text, PreferencesJsonContext.Default.AppPreferences) ??
                throw new JsonException("The file has no content.");
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The preferences in {FilePath} are damaged", _filePath);
            SetAside();
            return new AppPreferences();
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

    private void SetAside()
    {
        string asidePath = Path.ChangeExtension(_filePath, ".damaged.json");
        try
        {
            File.Move(_filePath, asidePath, overwrite: true);
            _logger.Warning("Kept the damaged preferences as {FilePath}", asidePath);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not keep a copy of the damaged preferences in {FilePath}", _filePath);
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
