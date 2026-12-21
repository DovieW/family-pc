#Requires -RunAsAdministrator
#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess,DefaultParameterSetName='Connect')]
param(
    [Parameter(Mandatory)][string]$Computer,
    [Parameter(Mandatory)][string]$ChildId,
    [Parameter(ParameterSetName='Connect',Mandatory)][string]$ExtensionId,
    [Parameter(ParameterSetName='Connect')][ValidateSet('Manual','Recommended','Required')][string]$Mode='Manual',
    [Parameter(ParameterSetName='Connect')][string]$UpdateUrl,
    [Parameter(ParameterSetName='Connect')][switch]$EnterpriseManaged,
    [Parameter(ParameterSetName='Remove',Mandatory)][switch]$Remove
)
. "$PSScriptRoot\Common.ps1"
. "$PSScriptRoot\Chrome.ps1"
Assert-FamilyPCMachine $Computer
if ($Remove) { $Mode = 'Remove' }
elseif ($ExtensionId -cnotmatch '\A[a-p]{32}\z') { throw 'Use the 32-letter ID of the verified Family PC extension.' }
if ($ChildId -cnotmatch '\A[a-z][a-z0-9-]{0,23}\z') { throw 'Invalid child ID.' }
if (-not $PSCmdlet.ShouldProcess("$Computer / $ChildId","Family PC Chrome requests ($Mode)")) { return }
$gate = [IO.File]::Open("$root\activation.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Test-Path -LiteralPath "$root\activation.json") { throw 'Wait for release activation or recovery.' }
    $release = [IO.File]::ReadAllText("$root\current.txt").Trim()
    Confirm-FamilyPCRelease $release
    $device = [IO.File]::ReadAllText("$root\device.json") | ConvertFrom-Json
    $match = @($device.children | Where-Object { $_.id -ceq $ChildId })
    if ($match.Count -ne 1) { throw 'Choose one enrolled child.' }
    $sid = [string]$match[0].sid
    if ($sid -cnotmatch '\AS-1-5-21-(?:[0-9]{1,10}-){3}[0-9]{1,10}\z' -or
        [IO.File]::ReadAllLines("$release\accounts.txt") -cnotcontains $sid) {
        throw 'Check the installed child roster.'
    }
    $user = Get-LocalUser -SID $sid
    $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
    if (-not $user.Enabled -or $admins -contains $sid -or
        $sid -eq [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) {
        throw 'Choose an enabled standard child account.'
    }
    if (-not $Remove -and [Reflection.AssemblyName]::GetAssemblyName("$release\FamilyPC.dll").Version -lt [version]'0.3.0') {
        throw 'Update Family PC to a release with the Chrome request host first.'
    }
    $hive = [Microsoft.Win32.Registry]::Users.OpenSubKey($sid,$true)
    if (-not $hive) { throw 'Sign into the child account, then switch to the administrator without signing the child out.' }
    try {
        Set-FamilyPCChromeHost -Hive $hive -Sid $sid -Release $release -ExtensionId $ExtensionId -Mode $Mode -UpdateUrl $UpdateUrl -EnterpriseManaged:$EnterpriseManaged
    } finally { $hive.Dispose() }
    [ordered]@{child=$ChildId; mode=$Mode; registered=(-not $Remove); browserVerified=$false} | ConvertTo-Json
} finally { $gate.Dispose() }
