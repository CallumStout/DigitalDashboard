using Material.Icons;
using SpotifyAPI.Web;

namespace DigitalDashboard.ViewModels;

public sealed class SpotifyDeviceViewModel(Device device)
{
    public string? Id => device.Id;
    public string Name => string.IsNullOrWhiteSpace(device.Name) ? "Unknown device" : device.Name;
    public bool IsActive => device.IsActive;
    public bool CanSelect => !IsActive && !device.IsRestricted && !string.IsNullOrWhiteSpace(Id);
    public string Status => device.IsRestricted ? "Restricted" : string.IsNullOrWhiteSpace(Id) ? "Unavailable" : "";

    public MaterialIconKind Icon => device.Type?.ToLowerInvariant() switch
    {
        "computer" => MaterialIconKind.Laptop,
        "smartphone" => MaterialIconKind.Cellphone,
        "tablet" => MaterialIconKind.Tablet,
        "speaker" or "avr" or "audiodongle" => MaterialIconKind.Speaker,
        "tv" or "stb" or "castvideo" => MaterialIconKind.Television,
        "gameconsole" => MaterialIconKind.GamepadVariant,
        "automobile" => MaterialIconKind.Car,
        _ => MaterialIconKind.Devices
    };
}
