using SRT.Core;

namespace SRT;

public sealed partial class Settings
{
    /// <summary>
    /// Your automations (the Automations page), in the order they run. Empty until you turn one on: an update adds none and turns
    /// none on. An older version reads this file and leaves the list out (its own behaviour is the same with or without it).
    /// </summary>
    public List<AutoSetup> Automations { get; set; } = new();
}
