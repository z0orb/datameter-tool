using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface ISettingsStore
{
    string SettingsPath { get; }
    bool LastLoadRecoveredFromCorruption { get; }
    AppSettings Load();
    void Save(AppSettings settings);
}
