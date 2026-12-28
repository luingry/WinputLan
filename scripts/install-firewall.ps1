[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory=$true)][string]$ProgramPath,
    [int]$Port = 45900
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $ProgramPath)) { throw "Program not found: $ProgramPath" }
if ($Port -lt 1 -or $Port -gt 65535) { throw 'Port must be 1..65535.' }
# Keep in sync with src/WinputLan.Core/FirewallRule.cs.
$name = 'Winput LAN (LAN TCP)'
$legacyName = 'Winput LAN (Private TCP)'
$description = 'Winput LAN secure peer input transport; TCP listen port, local subnet only, all profiles.'
$add = "advfirewall firewall add rule name=`"$name`" description=`"$description`" dir=in action=allow enable=yes profile=any remoteip=localsubnet protocol=TCP localport=$Port program=`"$ProgramPath`""
# One elevated cmd: drop the earlier Private-only rule and any previous copy of this rule, then add it.
$system = [Environment]::SystemDirectory
$netsh = Join-Path $system 'netsh.exe'
$script = "$netsh advfirewall firewall delete rule name=`"$legacyName`" >nul & $netsh advfirewall firewall delete rule name=`"$name`" >nul & $netsh $add"
if ($PSCmdlet.ShouldProcess("TCP $Port from the local subnet for $ProgramPath", 'Create explicit inbound firewall rule')) {
    $process = Start-Process (Join-Path $system 'cmd.exe') -ArgumentList '/c', $script -Verb RunAs -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "netsh failed with exit code $($process.ExitCode)." }
    Write-Host "Created '$name': TCP $Port, local subnet only, all profiles." -ForegroundColor Green
}
