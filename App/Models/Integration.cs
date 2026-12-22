namespace App.Models;

public partial class Integration
{
    public IReadOnlyDictionary<string, object?> SettingValues =>
        Settings as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>();


    public string? Setting(string key) => SettingValues.GetValueOrDefault(key)?.ToString();
}
