using System;

namespace WinputLan.Core
{
    // Inbound firewall rule for the peer transport: TCP on the listen port only, peers on the local subnet only,
    // on every network profile. A Private-only rule does nothing on a network Windows marks Public, so Windows
    // shows its own alert and "Allow" creates rules for every port, TCP and UDP, from any address.
    public static class FirewallRule
    {
        public const string StandaloneName = "Winput LAN (LAN TCP)";
        public const string HostedName = "Winput LAN (SwissTechKnife, LAN TCP)";
        public const string Description = "Winput LAN secure peer input transport; TCP listen port, local subnet only, all profiles.";

        // Names of earlier Private-profile rules, deleted when the current rule is created.
        public const string LegacyStandaloneName = "Winput LAN (Private TCP)";
        public const string LegacyHostedName = "Winput LAN (SwissTechKnife, Private TCP)";

        public static string BuildAddArguments(string programPath, int port, string ruleName)
        {
            if (string.IsNullOrWhiteSpace(programPath)) throw new ArgumentException("Program path is required.", "programPath");
            if (string.IsNullOrWhiteSpace(ruleName)) throw new ArgumentException("Rule name is required.", "ruleName");
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException("port");
            return string.Format(
                "advfirewall firewall add rule name=\"{0}\" description=\"{1}\" dir=in action=allow enable=yes profile=any remoteip=localsubnet protocol=TCP localport={2} program=\"{3}\"",
                ruleName.Replace("\"", string.Empty), Description, port, programPath.Replace("\"", string.Empty));
        }

        public static string BuildDeleteByNameArguments(string ruleName)
        {
            if (string.IsNullOrWhiteSpace(ruleName)) throw new ArgumentException("Rule name is required.", "ruleName");
            return "advfirewall firewall delete rule name=\"" + ruleName.Replace("\"", string.Empty) + "\"";
        }
    }
}
