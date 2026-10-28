#requires -Version 7
param([Parameter(Mandatory)][string]$Installer)
$ErrorActionPreference = 'Stop'
$installerPath = (Resolve-Path $Installer).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ('securebrowser-installer-test-' + [Guid]::NewGuid().ToString('N'))
$install = Join-Path $root 'app'
$data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ProtonProfiles'
if (Test-Path $data) { throw 'Installer test requires an empty runner data directory; existing user data will not be overwritten.' }
New-Item -ItemType Directory $data -Force | Out-Null
$marker = Join-Path $data 'installer-test-marker'
[IO.File]::WriteAllText($marker,'preserved')
$runtimeRoots=@(
  (Join-Path ${env:ProgramFiles(x86)} 'Microsoft/EdgeWebView/Application'),
  (Join-Path $env:ProgramFiles 'Microsoft/EdgeWebView/Application'),
  (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Microsoft/EdgeWebView/Application')
)
$runtimeFiles=@($runtimeRoots | Where-Object { Test-Path $_ } | ForEach-Object { Get-ChildItem $_ -Filter msedgewebview2.exe -Recurse -File })
if (!$runtimeFiles.Count) { throw 'Shared WebView2 Runtime prerequisite is missing from installer test runner.' }
$runtimeHashes=@($runtimeFiles | ForEach-Object { [pscustomobject]@{Path=$_.FullName;Hash=(Get-FileHash $_.FullName -Algorithm SHA256).Hash} })
# Only windows owned by this test are inspected; no desktop screenshot or command lines.
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class InstallerTestWindows {
  public sealed record WindowInfo(long Handle, uint ProcessId, string ClassName, string Title);
  private delegate bool Callback(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] private static extern bool EnumWindows(Callback cb, IntPtr l);
  [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder text, int count);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder text, int count);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
  public static WindowInfo[] ForProcess(uint processId) {
    var result = new List<WindowInfo>();
    EnumWindows((h,l) => {
      GetWindowThreadProcessId(h, out var pid);
      if (pid == processId) {
        var title = new StringBuilder(512); var cls = new StringBuilder(128);
        GetWindowText(h,title,title.Capacity); GetClassName(h,cls,cls.Capacity);
        result.Add(new WindowInfo(h.ToInt64(),pid,cls.ToString(),title.ToString()));
      }
      return true;
    }, IntPtr.Zero);
    return result.ToArray();
  }
}
'@
$script:operation = 0
function Save-OwnedProcessEvidence([string]$Path) {
  $processes = @(Get-CimInstance Win32_Process)
  $owned = [Collections.Generic.HashSet[uint32]]::new()
  foreach ($item in $processes) {
    if ($item.ExecutablePath -and ($item.ExecutablePath -eq $installerPath -or
        $item.ExecutablePath.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))) {
      [void]$owned.Add([uint32]$item.ProcessId)
    }
  }
  do {
    $added = $false
    foreach ($item in $processes) {
      if ($owned.Contains([uint32]$item.ParentProcessId) -and $owned.Add([uint32]$item.ProcessId)) { $added = $true }
    }
  } while ($added)
  @($processes | Where-Object { $owned.Contains([uint32]$_.ProcessId) } | ForEach-Object {
    [pscustomobject]@{ ProcessId=$_.ProcessId; ParentProcessId=$_.ParentProcessId; Name=$_.Name;
      Windows=@([InstallerTestWindows]::ForProcess($_.ProcessId)) }
  }) | ConvertTo-Json -Depth 5 | Set-Content $Path
}
function Run([string]$File,[string[]]$Arguments,[switch]$ExpectRefusal) {
  $script:operation++
  $logs = Join-Path $PWD 'artifacts/test-results'
  New-Item -ItemType Directory -Force $logs | Out-Null
  $log = Join-Path $logs ("installer-operation-$script:operation.log")
  Write-Output "Installer operation $script:operation starting: $([IO.Path]::GetFileName($File))"
  # -Wait observes Inno's temporary child as well as the launcher. Bound the whole
  # tree wait in a job, retaining owned process/window evidence before CI timeout.
  $job = Start-Job -ScriptBlock {
    param($file,$arguments,$log)
    $ErrorActionPreference = 'Stop'
    $p = Start-Process $file -ArgumentList ($arguments + ('/LOG="' + $log + '"')) -Wait -PassThru
    try { $p.ExitCode } finally { $p.Dispose() }
  } -ArgumentList $File,$Arguments,$log
  try {
    if (!(Wait-Job $job -Timeout 90)) {
      Save-OwnedProcessEvidence (Join-Path $logs "installer-operation-$script:operation-timeout.json")
      throw "Installer operation $script:operation exceeded 90 seconds; see owned process/window evidence."
    }
    $code = Receive-Job $job -ErrorAction Stop
    if ($job.State -ne 'Completed' -or $null -eq $code -or
        (!$ExpectRefusal -and $code -ne 0) -or ($ExpectRefusal -and $code -eq 0)) {
      throw "Installer operation failed: $code; see $log."
    }
    Write-Output "Installer operation $script:operation completed (exit $code)."
  } finally { Stop-Job $job; Remove-Job $job -Force }
}
function Check-HelperRefusal([string]$Executable,[bool]$Quiet) {
  $arguments = @('--remove-managed-data','--confirmed')
  if ($Quiet) { $arguments += '--quiet' }
  $p = Start-Process $Executable -ArgumentList $arguments -PassThru
  $sawDialog = $false
  try {
    $deadline = (Get-Date).AddSeconds(45)
    while (!$p.HasExited -and (Get-Date) -lt $deadline) {
      foreach ($window in [InstallerTestWindows]::ForProcess($p.Id)) {
        if ($window.ClassName -eq '#32770') {
          $sawDialog = $true
          if (!$Quiet -and $window.Title -eq 'SecureBrowser — удаление данных') {
            [void][InstallerTestWindows]::PostMessage([IntPtr]$window.Handle,0x0010,[IntPtr]::Zero,[IntPtr]::Zero)
          }
        }
      }
      Start-Sleep -Milliseconds 50
      $p.Refresh()
    }
    if (!$p.HasExited -or $p.ExitCode -ne 5 -or $sawDialog -eq $Quiet) {
      throw "Helper refusal mismatch: quiet=$Quiet; dialog=$sawDialog; exited=$($p.HasExited)."
    }
    Write-Output "PASS: helper refusal quiet=$Quiet; exit=5; dialog=$sawDialog."
  } finally {
    if (!$p.HasExited) { $p.Kill() } # Exact test-owned helper PID only.
    $p.Dispose()
  }
}

try {
  New-Item -ItemType Directory $root -Force | Out-Null
  $externalDownload=Join-Path $root 'external-download.txt'
  [IO.File]::WriteAllText($externalDownload,'external attachment preserved')
  $installArgs=@('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR="'+$install+'"'))
  Run $installerPath $installArgs
  Run $installerPath $installArgs
  if ([IO.File]::ReadAllText($marker) -ne 'preserved' -or !(Test-Path (Join-Path $install 'SecureBrowser.exe')) -or
      !(Test-Path (Join-Path $install 'SecureBrowser.Core.dll')) -or !(Test-Path (Join-Path $install 'Microsoft.Web.WebView2.Core.dll'))) { throw 'Install/update changed data or omitted payload.' }
  [xml]$props=Get-Content (Join-Path $PSScriptRoot '../Directory.Build.props')
  $binary=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $install 'SecureBrowser.exe'))
  if ($binary.ProductVersion.Split('+')[0] -ne $props.Project.PropertyGroup.Version) { throw 'Installed version mismatch.' }
  $browser = Start-Process (Join-Path $install 'SecureBrowser.exe') -PassThru
  try {
    $deadline = (Get-Date).AddSeconds(30)
    do {
      Start-Sleep -Milliseconds 100
      $browser.Refresh()
      if ($browser.HasExited) { throw "Installed GUI exited during startup: $($browser.ExitCode)" }
    } while ($browser.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline)
    if ($browser.MainWindowHandle -eq 0 -or $browser.MainWindowTitle -notlike '*SecureBrowser*' -or !(Test-Path (Join-Path $data 'profiles.db'))) { throw 'Installed production GUI did not initialize.' }
    if (!$browser.CloseMainWindow() -or !$browser.WaitForExit(30000) -or $browser.ExitCode -ne 0) { throw 'Installed production GUI did not close cleanly.' }
  } finally {
    if (!$browser.HasExited) { $browser.Kill() } # Exact test-owned application PID only.
    $browser.Dispose()
  }
  $database=Join-Path $data 'profiles.db'
  $databaseHash=(Get-FileHash $database -Algorithm SHA256).Hash
  Run (Join-Path $install 'unins000.exe') @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')
  if ([IO.File]::ReadAllText($marker) -ne 'preserved' -or (Get-FileHash $database -Algorithm SHA256).Hash -ne $databaseHash -or (Test-Path (Join-Path $install 'SecureBrowser.exe'))) { throw 'Default uninstall did not preserve metadata/remove binaries.' }
  Run $installerPath $installArgs
  if ((Get-FileHash $database -Algorithm SHA256).Hash -ne $databaseHash) { throw 'Reinstallation changed existing production metadata.' }
  # Match the application's shared lease: destructive operations must refuse
  # before touching marker/SQLite/credentials, and quiet refusals must not hang.
  $leasePath = Join-Path (Split-Path $data) '.ProtonProfiles.use.lock'
  $lease = [IO.FileStream]::new($leasePath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::Read,[IO.FileShare]::Read)
  try {
    Check-HelperRefusal (Join-Path $install 'SecureBrowser.exe') $true
    Check-HelperRefusal (Join-Path $install 'SecureBrowser.exe') $false
    Run (Join-Path $install 'unins000.exe') @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/REMOVEUSERDATA') -ExpectRefusal
    if ([IO.File]::ReadAllText($marker) -ne 'preserved' -or (Get-FileHash $database -Algorithm SHA256).Hash -ne $databaseHash -or
        !(Test-Path (Join-Path $install 'SecureBrowser.exe'))) { throw 'Refused removal changed data or application.' }
    Write-Output 'PASS: silent uninstaller refuses active lease without a dialog; application and metadata remain intact.'
  } finally { $lease.Dispose() }
  Run (Join-Path $install 'unins000.exe') @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/REMOVEUSERDATA')
  if ((Test-Path $data) -or (Test-Path (Join-Path $install 'SecureBrowser.exe'))) { throw 'Explicit data removal did not finish.' }
  if ([IO.File]::ReadAllText($externalDownload) -ne 'external attachment preserved') { throw 'Uninstall changed an external download.' }
  foreach ($runtimeFile in $runtimeHashes) {
    if (!(Test-Path $runtimeFile.Path) -or (Get-FileHash $runtimeFile.Path -Algorithm SHA256).Hash -ne $runtimeFile.Hash) { throw 'Uninstall changed shared WebView2 Runtime.' }
  }
  Write-Output 'PASS: per-user installer; complete versioned payload; real production GUI starts/closes; install/uninstall/reinstall preserves actual metadata hash; default uninstall preserves data; quiet helper/installer refuse active lease without waiting for UI; interactive helper displays refusal; explicit removal after lease release deletes managed data; external attachment and shared Runtime preserved.'
} finally {
  # Only test-created paths; a failed cleanup deliberately leaves evidence for inspection.
  if (Test-Path $root) { Remove-Item $root -Recurse -Force }
}
