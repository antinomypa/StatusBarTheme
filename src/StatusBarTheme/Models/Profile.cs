using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using StatusBarTheme.Services;

namespace StatusBarTheme.Models;

/// <summary>
/// A profile is a single JSON file containing a complete TranslucentTB
/// settings document. The file name doubles as the display name.
/// </summary>
public sealed class Profile : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _rawJson = "{}";
    private string _accent = "normal";
    private string _colorHex = "#00000000";
    private int _enabledModes;
    private bool _isActive;

    public Profile(string filePath, string rawJson)
    {
        FilePath = filePath;
        _rawJson = rawJson;
        _name = Path.GetFileNameWithoutExtension(filePath);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FilePath { get; set; }

    public string FileName => Path.GetFileName(FilePath);

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string RawJson
    {
        get => _rawJson;
        set => _rawJson = value;
    }

    public string Accent
    {
        get => _accent;
        set
        {
            if (SetField(ref _accent, value))
            {
                OnPropertyChanged(nameof(AccentLabel));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public string ColorHex
    {
        get => _colorHex;
        set => SetField(ref _colorHex, value);
    }

    public int EnabledModes
    {
        get => _enabledModes;
        set
        {
            if (SetField(ref _enabledModes, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetField(ref _isActive, value);
    }

    public string AccentLabel => Accent switch
    {
        "opaque" => Loc.T("不透明"),
        "clear" => Loc.T("透明"),
        "blur" => Loc.T("模糊"),
        "acrylic" => Loc.T("亚克力"),
        _ => Loc.T("普通"),
    };

    public string Summary => Loc.Format(
        "{0} · {1} 个动态模式",
        "{0} · {1} dynamic mode(s)",
        AccentLabel,
        EnabledModes);

    public string ActiveLabel => Loc.T("当前");

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(AccentLabel));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ActiveLabel));
    }

    public static Profile Load(string filePath)
    {
        var raw = File.ReadAllText(filePath);
        var profile = new Profile(filePath, raw);
        profile.RefreshFromJson();
        return profile;
    }

    public void RefreshFromJson()
    {
        var root = ProfileDocument.Parse(RawJson);
        var desktop = ProfileDocument.GetAppearance(root, "desktop_appearance");

        Name = Path.GetFileNameWithoutExtension(FilePath);
        Accent = ProfileDocument.GetString(desktop, "accent", "normal");
        ColorHex = ProfileDocument.GetString(desktop, "color", "#00000000");
        EnabledModes = ProfileDocument.GetEnabledModeCount(root);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
