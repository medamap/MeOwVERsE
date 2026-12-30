namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The configuration file of the bootstrap (TOWER-M2 design 2.1).
///
/// The file is <c>tower-bootstrap.ini</c>. It is a plain text file in the ini shape, and it holds
/// no code at all: the settings of the tower are meant to be replaceable, and a file that holds
/// executable code is an attack surface (spec 5.5).
///
/// The file is read with three keys and no other:
///
/// - <c>bootstrap_user</c> — the user id of the bootstrap credential. The default is <c>boss</c>.
/// - <c>bootstrap_password</c> — the password of the bootstrap credential. The default is
///   <c>boss</c>.
/// - <c>bootstrap_enabled</c> — whether the bootstrap credential is enabled. The default is
///   <c>true</c>.
///
/// The shape of the file:
///
/// - one line is one key, written as <c>key = value</c>.
/// - a line that starts with <c>#</c> or <c>;</c> is a comment.
/// - the spaces around the value are trimmed.
/// - no section is used (<c>[section]</c>), so that two keys never collide.
/// - a key the tower does not know is ignored. It is not an error: the file stays forward
///   compatible with a later version of the tower.
///
/// The absence of the file is not an error either. The tower holds no bootstrap credential then,
/// and the bootstrap credential of the default (<c>boss</c> / <c>boss</c>) does NOT start working:
/// a tower that is not configured must not be open (design 2.1 and 8).
/// </summary>
public sealed class BootstrapConfig
{
    /// <summary>The name of the configuration file of the bootstrap.</summary>
    public const string FileName = "tower-bootstrap.ini";

    /// <summary>The key of the user id of the bootstrap credential.</summary>
    public const string KeyUser = "bootstrap_user";

    /// <summary>The key of the password of the bootstrap credential.</summary>
    public const string KeyPassword = "bootstrap_password";

    /// <summary>The key that turns the bootstrap credential on and off.</summary>
    public const string KeyEnabled = "bootstrap_enabled";

    /// <summary>The default user id of the bootstrap credential.</summary>
    public const string DefaultUser = "boss";

    /// <summary>The default password of the bootstrap credential.</summary>
    public const string DefaultPassword = "boss";

    /// <summary>The default of the enabled flag of the bootstrap credential.</summary>
    public const bool DefaultEnabled = true;

    /// <summary>
    /// Creates a configuration.
    /// </summary>
    /// <param name="present">Whether the configuration file exists.</param>
    /// <param name="user">The user id of the bootstrap credential.</param>
    /// <param name="password">The password of the bootstrap credential.</param>
    /// <param name="enabled">Whether the bootstrap credential is enabled.</param>
    public BootstrapConfig(bool present, string user, string password, bool enabled)
    {
        Present = present;
        User = user;
        Password = password;
        Enabled = enabled;
    }

    /// <summary>Whether the configuration file exists.</summary>
    public bool Present { get; }

    /// <summary>The user id of the bootstrap credential.</summary>
    public string User { get; }

    /// <summary>The password of the bootstrap credential.</summary>
    public string Password { get; }

    /// <summary>Whether the bootstrap credential is enabled.</summary>
    public bool Enabled { get; }

    /// <summary>
    /// The configuration of a tower that holds no configuration file.
    ///
    /// The credential of a tower without a file is not the default one: there is no credential at
    /// all. The defaults of the file apply to the keys the file does not write.
    /// </summary>
    public static BootstrapConfig Absent() =>
        new(false, DefaultUser, DefaultPassword, DefaultEnabled);

    /// <summary>
    /// Reads the configuration file.
    ///
    /// A file that cannot be read is treated as an absent file: the tower holds no credential then
    /// and the front shows the uninitialized screen. A file that cannot be read is never an
    /// enabled credential.
    /// </summary>
    /// <param name="path">The path of the configuration file.</param>
    public static BootstrapConfig Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Absent();
        if (!File.Exists(path)) return Absent();
        string raw;
        try
        {
            raw = File.ReadAllText(path);
        }
        catch (IOException)
        {
            return Absent();
        }
        catch (UnauthorizedAccessException)
        {
            return Absent();
        }
        return Parse(raw);
    }

    /// <summary>
    /// Parses the text of a configuration file.
    ///
    /// The parsing is the shape of the file and nothing else: no section is used, a comment is a
    /// line that starts with <c>#</c> or <c>;</c>, the spaces around a value are trimmed, and a key
    /// the tower does not know is ignored.
    /// </summary>
    /// <param name="raw">The text of the file.</param>
    public static BootstrapConfig Parse(string raw)
    {
        var values = ValuesOf(raw);

        var user = DefaultUser;
        if (values.TryGetValue(KeyUser, out var declaredUser)) user = declaredUser;

        var password = DefaultPassword;
        if (values.TryGetValue(KeyPassword, out var declaredPassword)) password = declaredPassword;

        var enabled = DefaultEnabled;
        if (values.TryGetValue(KeyEnabled, out var declaredEnabled)) enabled = IsEnabledValue(declaredEnabled);

        return new BootstrapConfig(true, user, password, enabled);
    }

    /// <summary>
    /// Whether the credential of this configuration may be used.
    ///
    /// A configuration without a file holds no credential at all, and a configuration whose file
    /// was turned off holds none either. The state of the tower (whether an administrator was
    /// registered already) is not part of this answer: it belongs to the bootstrap service.
    /// </summary>
    public bool HoldsCredential() => Present && Enabled;

    /// <summary>
    /// The values the file writes, keyed by their key.
    ///
    /// The later line of a key wins, because the file is read as it is written: an operator who
    /// writes a key twice means the last one.
    /// </summary>
    /// <param name="raw">The text of the file.</param>
    private static Dictionary<string, string> ValuesOf(string raw)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;

            // A section is not part of the shape of the file. A line that opens one is skipped,
            // and so is a line that holds no separator.
            if (line.StartsWith('[')) continue;

            var separator = line.IndexOf('=');
            if (separator < 0) continue;

            var key = line[..separator].Trim().ToLowerInvariant();
            var value = line[(separator + 1)..].Trim();
            if (key.Length == 0) continue;
            values[key] = value;
        }
        return values;
    }

    /// <summary>
    /// Whether a value of the enabled key turns the credential on.
    ///
    /// The flag is written as a word. <c>1</c>, <c>true</c>, <c>yes</c> and <c>on</c> turn the
    /// credential on, and every other value turns it off. A value that is not understood turns the
    /// credential off: the safe side of an unclear setting is the one that opens nothing.
    /// </summary>
    /// <param name="value">The value of the key.</param>
    private static bool IsEnabledValue(string value)
    {
        var normalized = value.ToLowerInvariant();
        return normalized is "1" or "true" or "yes" or "on";
    }
}
