using InputPilot.Core.Config;
using InputPilot.Core.Ime;

namespace InputPilot.Core.Engine;

/// <summary>
/// Decides when to switch. A rule applies once, on entering a place. After a short settling time any
/// difference is the user's own choice and is left alone until they leave and come back.
/// </summary>
public sealed class SwitchPolicy
{
    public const long SettleMs = 400;

    private readonly Dictionary<string, InputState> _last = new();
    private readonly Dictionary<string, (InputState Rule, InputState Choice)> _manual = new();
    private Place? _place;
    private InputState? _wanted;
    private long _enteredAt;
    private bool _fromShortcut;

    // Only changes affecting the current decision count as re-entry.
    private readonly record struct Place(nint Window, string Key, InputState? Rule, InputState? Fallback,
        bool RestoreLast, bool RestoreManual, bool Enabled)
    {
        public static Place Resolve(InputContext context, AppConfig config)
        {
            var (key, rule) = context.Match(config);
            return new(context.Window, key, rule, rule is null ? config.DefaultState : null,
                rule is null && config.Default == DefaultAction.RestoreLast, rule is not null && config.RestoreManual, config.Enabled);
        }
    }

    public bool IsNewPlace(InputContext context, AppConfig config) => _place != Place.Resolve(context, config);

    /// <summary>Returns the state to switch to, or null to leave things as they are.</summary>
    public InputState? Enter(InputContext context, AppConfig config, long now)
    {
        var place = Place.Resolve(context, config);
        _place = place;
        _enteredAt = now;
        _fromShortcut = false;
        if (place.Rule is { } rule)
        {
            _last.Remove(place.Key);
            if (place.RestoreManual && _manual.TryGetValue(place.Key, out var saved) && saved.Rule == rule)
                return _wanted = saved.Choice;
            _manual.Remove(place.Key);
            return _wanted = rule;
        }
        _manual.Remove(place.Key);
        _wanted = place.RestoreLast && _last.TryGetValue(place.Key, out var state) ? state : place.Fallback;
        return _wanted;
    }

    /// <summary>Feeds a reading taken in the current place. Returns a state to re-apply while still settling.</summary>
    public InputState? Observe(InputState state, long now, InputState? identified = null)
    {
        if (_place is not { } place || state == InputState.Unknown) return null;
        var actual = identified ?? state;
        if (_wanted is { } wanted && (place.Enabled || _fromShortcut) && !actual.Meets(wanted) && now - _enteredAt < SettleMs) return wanted;
        if (place.Rule is not { } rule) _last[place.Key] = state;
        else if (place.RestoreManual && place.Enabled)
        {
            if (actual.Meets(rule)) _manual.Remove(place.Key);
            else _manual[place.Key] = (rule, state);
        }
        return null;
    }

    /// <summary>
    /// The user asked for a state by shortcut. It settles like a rule does, because the IME may react to the
    /// shortcut's own keys a moment later.
    /// </summary>
    public void Choose(InputState state, long now) => (_wanted, _enteredAt, _fromShortcut) = (state, now, true);
}
