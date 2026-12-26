using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Screenbox.Core.Services;

namespace Screenbox.App.Localization;

public sealed class LocEntry : INotifyPropertyChanged
{
    private readonly string _key;
    private readonly string _fallback;

    public LocEntry(string key, string fallback)
    {
        _key = key;
        _fallback = fallback;
    }

    public string Value => Localizer.Get(_key, _fallback);

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void NotifyChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
}

public static class Localizer
{
    private static readonly ConcurrentDictionary<(string Key, string Fallback), LocEntry> Entries = new();
    private static IResourceService? _service;

    public static void Attach(IResourceService service)
    {
        if (_service is not null)
            _service.LanguageChanged -= OnLanguageChanged;

        _service = service;
        _service.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private static void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Refresh();
        else
            Dispatcher.UIThread.Post(Refresh);
    }

    public static string Get(string key, string fallback) =>
        _service?.GetString(key, fallback) ?? fallback;

    public static string Format(string key, string fallback, params object[] args)
    {
        string template = Get(key, fallback);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public static LocEntry GetEntry(string key, string fallback) =>
        Entries.GetOrAdd((key, fallback), k => new LocEntry(k.Key, k.Fallback));

    public static void Refresh()
    {
        foreach (LocEntry entry in Entries.Values)
            entry.NotifyChanged();
    }
}

public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
        Key = string.Empty;
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; }

    public string? Fallback { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(LocEntry.Value))
        {
            Source = Localizer.GetEntry(Key, Fallback ?? Key),
            Mode = BindingMode.OneWay
        };
}
