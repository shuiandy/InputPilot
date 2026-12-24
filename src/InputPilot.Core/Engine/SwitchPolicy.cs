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

    private readonly Dictionary<string, InputState> _last = new(StringComparer.OrdinalIgnoreCase);
    private (nint Window, string Key)? _place;
    private InputState? _wanted;
    private long _enteredAt;

    public bool IsNewPlace(InputContext context, AppConfig config) => _place != (context.Window, context.Key(config));

    /// <summary>Returns the state to switch to, or null to leave things as they are.</summary>
    public InputState? Enter(InputContext context, AppConfig config, long now)
    {
        string key = context.Key(config);
        _place = (context.Window, key);
        _enteredAt = now;
        InputState? remembered = _last.TryGetValue(key, out var state) ? state : null;
        _wanted = context.Rule(config) is { } rule
            ? (config.RestoreManual ? remembered ?? rule : rule)
            : config.Default == DefaultAction.RestoreLast ? remembered : config.DefaultState;
        return _wanted;
    }

    /// <summary>Feeds a reading taken in the current place. Returns a state to re-apply while still settling.</summary>
    public InputState? Observe(InputState state, long now)
    {
        if (_place is not { } place || state == InputState.Unknown) return null;
        if (_wanted is { } wanted && !state.Meets(wanted) && now - _enteredAt < SettleMs) return wanted;
        _last[place.Key] = state;
        return null;
    }

    /// <summary>
    /// The user asked for a state by shortcut. It settles like a rule does, because the IME may react to the
    /// shortcut's own keys a moment later.
    /// </summary>
    public void Choose(InputState state, long now) => (_wanted, _enteredAt) = (state, now);

    /// <summary>Forget the current place so the next look counts as entering it, e.g. after a rule was edited.</summary>
    public void Reset() => _place = null;
}
