namespace Kaos.Engine;

/// <summary>
/// Command line:
/// <code>
/// KAOS-Manager.exe                  start, or open settings in the running copy
/// KAOS-Manager.exe --quit           close the running copy
/// KAOS-Manager.exe --replace        close the running copy and start in its place (after an update)
/// KAOS-Manager.exe --settings-root &lt;dir&gt;  use another settings folder (testing)
/// KAOS-Manager.exe --client-exe &lt;name&gt;    treat another program as the EVE client (testing)
/// KAOS-Manager.exe --import-from &lt;dir&gt;  a test copy's 1.x profiles folder for the first-start import (testing)
/// </code>
/// The testing options also give the copy its own pipe, so it can run next to a normal copy. Only a normal copy
/// imports the 1.x profiles on its first start, unless a test copy is given --import-from.
/// </summary>
internal sealed record Options(bool Quit, bool Replace, string? SettingsRoot, string ClientExe, string? ImportFrom = null)
{
    public const string DefaultClientExe = "exefile.exe";

    public bool IsTestInstance => SettingsRoot is not null || !string.Equals(ClientExe, DefaultClientExe, StringComparison.OrdinalIgnoreCase);

    public static Options Parse(string[] args)
    {
        bool quit = false, replace = false;
        string? root = null, importFrom = null;
        var exe = DefaultClientExe;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--quit": quit = true; break;
                case "--replace": replace = true; break;
                case "--settings-root" when i + 1 < args.Length: root = args[++i]; break;
                case "--client-exe" when i + 1 < args.Length: exe = args[++i]; break;
                case "--import-from" when i + 1 < args.Length: importFrom = args[++i]; break;
                default: throw new ArgumentException($"Unknown option: {args[i]}");
            }
        }
        return new Options(quit, replace, root, exe, importFrom);
    }
}
