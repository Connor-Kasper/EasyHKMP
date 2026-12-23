// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
namespace Hkmp.Api.Addon;

/// <summary>
/// Abstract base class for addons.
/// </summary>
public abstract class Addon {
    /// <summary>
    /// The ID that a client gets for an addon that the server does not have. It is not used in that game then.
    /// </summary>
    internal const byte NoId = byte.MaxValue;

    /// <summary>
    /// The maximum length of the name string for an addon.
    /// </summary>
    public const int MaxNameLength = 20;

    /// <summary>
    /// The maximum length of the version string for an addon.
    /// </summary>
    public const int MaxVersionLength = 10;

    /// <summary>
    /// The internal ID assigned to this addon.
    /// </summary>
    internal byte? Id { get; set; }

    /// <summary>
    /// The network sender object if it has been registered.
    /// </summary>
    internal object NetworkSender;

    /// <summary>
    /// The network receiver object if it has been registered.
    /// </summary>
    internal object NetworkReceiver;
}
