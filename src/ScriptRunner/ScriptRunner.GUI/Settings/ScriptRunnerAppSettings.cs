using System.Collections.Generic;
using ScriptRunner.GUI.ViewModels;
using static ScriptRunner.GUI.ViewModels.MainWindowViewModel;

namespace ScriptRunner.GUI.Settings;

public class ScriptRunnerAppSettings
{
    public LayoutSettings? Layout { get; set; }
    public Dictionary<string, CommandInstallationStatus> InstalledActions { get; set; }
    public List<string> FavoriteActions { get; set; } = new();
    public List<FavoritePreset> FavoritePresets { get; set; } = new();
    public List<ConfigScriptEntry>? ConfigScripts { get; set; }
    public List<VaultBinding> VaultBindings { get; set; }
    public List<ActionDefaultOverrides> DefaultOverrides { get; set; }
    public List<ActionExtraPredefinedParameterSet> ExtraParameterSets { get; set; }
    public Dictionary<string, RecentAction>? Recent { get; set; } = new();
    public McpServerSettings McpServer { get; set; } = new();
}

public record ConfigScriptEntry
{
    public string Name { get; set; }
    public string Path { get; set; }
    public ConfigScriptType Type { get; set; }
    public bool Recursive { get; set; }
}

public class CommandInstallationStatus
{
    public bool IsInstalled { get; set; }
}

public class VaultBinding
{
    public string ActionName { get; set; }
    public string? SourceName { get; set; }
    public string ParameterName { get; set; }
    public string VaultKey { get; set; }
    public string? ParameterSetName { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string PresetDisplay => ParameterSetName ?? "*";
    [System.Text.Json.Serialization.JsonIgnore]
    public string ActionDisplay => string.IsNullOrWhiteSpace(SourceName) ? ActionName : $"{ActionName} ({SourceName})";
}

public class ActionDefaultOverrides
{
    public string ActionName { get; set; }
    public string? SourceName { get; set; }
    public Dictionary<string,string> Defaults { get; set; }
}
public class ActionExtraPredefinedParameterSet
{
    public string ActionName { get; set; }
    public string? SourceName { get; set; }
    public string Description { get; set; }
    public Dictionary<string,string> Arguments { get; set; }
}

public record FavoritePreset(string ActionKey, string PresetName);
