using System.Globalization;
namespace Knobwave.Data;

/// One thing in the home, from Google Home (its id has a slash) or Home Assistant.
public sealed record Entity(string Id, string Name, string State, string? Area, double? Level, double? Target, double? Current, string Unit, string DeviceClass)
{
    public bool NeedsPin { get; init; }
    /// What its options page can offer.
    public bool Colour { get; init; } public bool White { get; init; } public IReadOnlyList<string> Modes { get; init; } = [];
    /// Its fan can run for a while by itself.
    public bool FanTimer { get; init; } public bool FanOn { get; init; }
    /// A Nest camera: Google Home can talk through it, Home Assistant cannot.
    public bool Nest { get; init; }
    public bool HasOptions => !Sensitive && (FanTimer || Colour || White || Modes.Count > 1 || Level is not null && Domain is "light" or "fan" or "cover" or "media_player");
    public string Domain => Id[..Id.IndexOf('.')];
    public bool FromGoogle => Id.Contains('/');
    public bool Available => State is not ("unavailable" or "unknown" or "");
    public bool On => Domain switch { "cover" or "valve" => State == "open", "lock" => State == "unlocked", "climate" => State != "off", "media_player" => State is "playing" or "on" or "paused", "vacuum" or "lawn_mower" => State is "cleaning" or "running" or "mowing", "appliance" => State is "running" or "on", "alarm_control_panel" => State.StartsWith("armed"), _ => State == "on" };
    /// On its way, or not known for sure: not the moment to press it again.
    public bool Moving => State is "unlocking" or "locking" or "opening" or "closing" or "checking" or "arming" or "pending";
    /// Reached what was asked for. A lock that only says it is opening has not.
    public bool Is(bool want) => Domain switch { "lock" => State == (want ? "unlocked" : "locked"), "cover" or "valve" => State == (want ? "open" : "closed"), "alarm_control_panel" => want ? State.StartsWith("armed") : State == "disarmed", _ => On == want };
    /// Things that open the house, or make noise in it, need a second tap.
    public bool Sensitive => Domain is "lock" or "alarm_control_panel" or "siren" or "valve" || Domain == "cover" && DeviceClass is "garage" or "gate" or "door";
    /// A cover that does not say what it is may be a bed or a garage door: a single tap or a swipe must not move it.
    public bool Careful => Sensitive || Domain == "cover" && !FromGoogle && DeviceClass is not ("blind" or "curtain" or "shade" or "shutter" or "awning" or "window" or "damper");
    public bool Readable => Domain is "sensor" or "binary_sensor";
    public bool Alert => Domain == "sensor" ? DeviceClass == "alert" : Domain == "binary_sensor" && State == "on" && DeviceClass is "smoke" or "gas" or "carbon_monoxide" or "moisture" or "safety" or "tamper" or "problem" || State is "jammed" or "triggered";
    /// Belongs on the Security page.
    public bool Guards => Sensitive || Domain == "sensor" && DeviceClass is "alert" or "safety" || Domain == "binary_sensor" && DeviceClass is not "" || Domain is "light" or "switch" && DeviceClass == "camera";
    public string Words
    {
        get
        {
            if (Domain == "sensor") return char.IsDigit(State.LastOrDefault()) ? $"{State}{(Unit.StartsWith('°') ? "" : " ")}{Unit}".Trim() : Start(State);
            if (Domain == "binary_sensor") return DeviceClass switch { "door" or "window" or "garage_door" or "opening" or "garage" or "gate" => On ? "Open" : "Closed", "lock" => On ? "Unlocked" : "Locked", "motion" or "occupancy" or "presence" => On ? "Motion" : "No motion", "moisture" => On ? "Water!" : "Dry", "smoke" or "gas" or "carbon_monoxide" => On ? "Detected!" : "Clear", _ => On ? "On" : "OK" };
            return Domain is "scene" or "script" or "button" or "input_button" ? "Tap to run" : Moving ? Start(State) + "…" : State == "unclear" ? "No reading" : Start(State);
        }
    }
    static string Start(string s) => s == "" ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..].Replace('_', ' ');
}

/// How the last press went. Done only once the device itself reports it.
public enum Reply { Sending, Pin, Wrong, Blocked, Yes, Failed, Sent, Done, Quiet }
public sealed record Command(int No, Entity Item, bool Want, Reply Reply, string Note = "");

/// What the Home and Security pages need from a smart home.
public interface ISmartHome
{
    IReadOnlyList<Entity> Entities { get; } string Status { get; } bool Connected { get; } Command? Last { get; }
    /// pin: for things that ask for one. yes: the owner has confirmed it.
    void Send(Entity e, bool want, string pin = "", bool yes = false); void SetLevel(Entity e, double v); void SetTarget(Entity e, double t);
    /// fan (minutes, 0 for off), mode (text), white (kelvin) or colour (0xRRGGBB)
    void Choose(Entity e, string what, object value);
}
