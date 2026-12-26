using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Screenbox.Core.Services;

/// <summary>
/// Atomic JSON-backed settings storage replacing Windows.Storage.ApplicationData.LocalSettings.
/// </summary>
public sealed class JsonSettingsStorage : ISettingsStorage
{
    private readonly string _filePath;
    private readonly ILogger<JsonSettingsStorage> _logger;
    private readonly object _lock = new();
    private Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);

    public JsonSettingsStorage(IAppPathsService paths, ILogger<JsonSettingsStorage> logger)
        : this(Path.Combine(paths.ConfigDirectory, "settings.json"), logger)
    {
    }

    public JsonSettingsStorage(string filePath, ILogger<JsonSettingsStorage> logger)
    {
        _filePath = filePath;
        _logger = logger;
        Load();
    }

    public T GetValue<T>(string key, T defaultValue)
    {
        lock (_lock)
        {
            if (!_values.TryGetValue(key, out JsonElement element))
                return defaultValue;

            try
            {
                return element.Deserialize<T>() ?? defaultValue;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to deserialize setting '{Key}', returning default.", key);
                return defaultValue;
            }
        }
    }

    public void SetValue<T>(string key, T value)
    {
        lock (_lock)
        {
            _values[key] = JsonSerializer.SerializeToElement(value);
            Save();
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_filePath))
                return;

            try
            {
                string json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
                if (loaded is not null)
                {
                    _values = new Dictionary<string, JsonElement>(loaded, StringComparer.Ordinal);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load settings from '{Path}'. Starting with defaults.", _filePath);
                _values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            }
        }
    }

    private void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = _filePath + ".tmp";
            string json = JsonSerializer.Serialize(_values, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save settings to '{Path}'.", _filePath);
        }
    }
}
