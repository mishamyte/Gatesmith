# Drives one Matrix_config_v15.exe process (by PID) through a list of UI steps, then dumps every control, the
# log memo and any dialog that appeared, and closes the original (not with -KeepOpen). Run by harness.py; the
# original talks to the simulated reader.
#
# Steps (joined with '|'):
#   click:<button caption>          e.g. click:Read param
#   check:<caption>[#n] / uncheck:<caption>[#n]   n picks the n-th control with that caption (1-based)
#   select:<item text>              picks the item in the one combo box that has it (not the port combo)
#   text:<value>                    sets the only TEdit (open time)
#   wait:<ms>
#   tabs                            opens every tab again: the original creates a control shown since then only
#                                   when its tab is shown (the Z-2 filter boxes after Read param)
#   snap                            saves a PNG of every tab as <OutPrefix>-tab<n>.png
param(
  [Parameter(Mandatory)][int]$ProcessId,
  [Parameter(Mandatory)][string]$Port,
  [Parameter(Mandatory)][string]$OutPrefix,
  # Steps joined with '|': powershell -File cannot bind several arguments to one array parameter.
  [string]$Steps = '',
  # Leaves the original open (a hardware run: the user closes it, or the caller does, once the reader is done).
  [switch]$KeepOpen
)
$ErrorActionPreference = 'Stop'

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
using System.Drawing; using System.Drawing.Imaging;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, StringBuilder l, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  struct RECT { public int L, T, R, B; }

  public static List<IntPtr> Top(uint pid) {
    var a = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid) a.Add(h); return true; }, IntPtr.Zero);
    return a;
  }
  public static List<IntPtr> Kids(IntPtr parent) {
    var a = new List<IntPtr>(); EnumChildWindows(parent, (h, l) => { a.Add(h); return true; }, IntPtr.Zero); return a;
  }
  public static string Cls(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
  public static long Send(IntPtr h, uint m, long w, long l) {
    // LRESULT from a 32-bit process: sign-extend the low 32 bits, so CB_ERR (-1) stays -1.
    IntPtr r; SendMessageTimeout(h, m, (IntPtr)w, (IntPtr)l, 2, 30000, out r); return (long)(int)(long)r;
  }
  public static string Text(IntPtr h) {
    int n = (int)Send(h, 0x000E, 0, 0); var s = new StringBuilder(n + 2); IntPtr r;
    SendMessageTimeout(h, 0x000D, (IntPtr)(n + 1), s, 2, 5000, out r); return s.ToString();
  }
  public static void SetText(IntPtr h, string text) { IntPtr r; SendMessageTimeout(h, 0x000C, IntPtr.Zero, text, 2, 5000, out r); }
  public static string Item(IntPtr h, int i) {
    int n = (int)Send(h, 0x0149, i, 0); if (n < 0) return null; var s = new StringBuilder(n + 2); IntPtr r;
    SendMessageTimeout(h, 0x0148, (IntPtr)i, s, 2, 5000, out r); return s.ToString();
  }
  public static bool OwnVisible(IntPtr h) { return (GetWindowLong(h, -16) & 0x10000000) != 0; }
  // WM_COMMAND to the parent, as the control itself would send it: Delphi routes it back as CN_COMMAND.
  public static long Command(IntPtr ctrl, int code) {
    return Send(GetParent(ctrl), 0x0111, ((long)code) << 16, (long)ctrl);
  }
  public static void Snap(IntPtr h, string path) {
    RECT r; GetWindowRect(h, out r);
    using (var b = new Bitmap(r.R - r.L, r.B - r.T)) {
      using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
      b.Save(path, ImageFormat.Png);
    }
  }
}
'@

$log = [System.Collections.Generic.List[object]]::new()
$dialogs = [System.Collections.Generic.List[object]]::new()
function Fail($msg) { Write-Output "ABORT: $msg"; exit 2 }

$main = [IntPtr]::Zero
for ($i = 0; $i -lt 120 -and $main -eq [IntPtr]::Zero; $i++) {
  foreach ($h in [W]::Top([uint32]$ProcessId)) { if ([W]::Cls($h) -eq 'TForm1' -and [W]::IsWindowVisible($h)) { $main = $h } }
  if ($main -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 250 }
}
if ($main -eq [IntPtr]::Zero) { Fail 'main window of the original (TForm1) not found' }
Start-Sleep -Milliseconds 500

# Message boxes (#32770) and Delphi MessageDlg forms (TMessageForm): record their text and close them.
# Only these classes: Delphi's TApplication window is also a visible top-level window, and closing it quits the original.
function Close-Dialogs($after) {
  foreach ($h in [W]::Top([uint32]$ProcessId)) {
    if ([W]::Cls($h) -notin '#32770', 'TMessageForm' -or -not [W]::IsWindowVisible($h)) { continue }
    $texts = @([W]::Kids($h) | ForEach-Object { [W]::Text($_) } | Where-Object { $_ })
    $dialogs.Add([ordered]@{ after = $after; cls = [W]::Cls($h); title = [W]::Text($h); texts = $texts })
    $btn = @([W]::Kids($h) | Where-Object { [W]::Cls($_) -in 'Button', 'TButton' })
    if ($btn.Count -gt 0) { [void][W]::Command($btn[0], 0) } else { [void][W]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) }
    Start-Sleep -Milliseconds 300
  }
}

function Find-Control($cls, $caption) {
  $n = 1
  if ($caption -match '^(.*)#(\d+)$') { $caption = $Matches[1]; $n = [int]$Matches[2] }
  $hits = @([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq $cls -and [W]::Text($_) -eq $caption })
  if ($hits.Count -lt $n) {
    $seen = @([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq $cls } | ForEach-Object { "'" + [W]::Text($_) + "'" }) -join ', '
    Fail "no $cls '$caption' #$n (found $($hits.Count)); $cls captions: $seen"
  }
  return $hits[$n - 1]
}

function Dump-All {
  foreach ($h in [W]::Kids($main)) {
    $cls = [W]::Cls($h)
    $o = [ordered]@{ cls = $cls; text = $(if ($cls -eq 'TMemo') { '' } else { [W]::Text($h) });
                     visible = [W]::OwnVisible($h); enabled = [W]::IsWindowEnabled($h) }
    if ($cls -eq 'TCheckBox') { $o.checked = ([W]::Send($h, 0x00F0, 0, 0) -eq 1) }
    if ($cls -eq 'TComboBox') {
      $sel = [W]::Send($h, 0x0147, 0, 0); $o.sel = $sel
      $o.selText = $(if ($sel -ge 0) { [W]::Item($h, [int]$sel) } else { $null })
      $o.items = @(0..([Math]::Max(0, [W]::Send($h, 0x0146, 0, 0) - 1)) | ForEach-Object { [W]::Item($h, $_) } | Where-Object { $_ -ne $null })
    }
    [pscustomobject]$o
  }
}

# Delphi creates a tab's controls only when the tab is first shown: visit every tab, then go back to the first.
function Visit-Tabs {
  $pc = @([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq 'TPageControl' })
  if ($pc.Count -ne 1) { return }
  $tabs = [W]::Send($pc[0], 0x1304, 0, 0)                  # TCM_GETITEMCOUNT
  for ($t = $tabs - 1; $t -ge 0; $t--) { [void][W]::Send($pc[0], 0x1330, $t, 0); Start-Sleep -Milliseconds 150 }
}

# 1. Select the simulated port (the combo that lists it).
$portCombo = $null; $portIndex = -1
foreach ($c in [W]::Kids($main)) {
  if ([W]::Cls($c) -ne 'TComboBox') { continue }
  $n = [W]::Send($c, 0x0146, 0, 0)
  for ($k = 0; $k -lt $n; $k++) { if ([W]::Item($c, $k) -eq $Port) { $portCombo = $c; $portIndex = $k } }
}
if ($null -eq $portCombo) { Fail "port $Port is not in the original's list" }
[void][W]::Send($portCombo, 0x014E, $portIndex, 0)     # CB_SETCURSEL
[void][W]::Command($portCombo, 1)                       # CBN_SELCHANGE -> cbComSelect
Start-Sleep -Milliseconds 300
Close-Dialogs 'select port'
Visit-Tabs

# 2. Steps.
foreach ($step in @($Steps -split '\|' | Where-Object { $_ })) {
  $verb, $arg = $step -split ':', 2
  switch ($verb) {
    'click' { [void][W]::Command((Find-Control 'TButton' $arg), 0) }     # BN_CLICKED: returns when the handler is done
    'check' {
      $cb = Find-Control 'TCheckBox' $arg
      if ([W]::Send($cb, 0x00F0, 0, 0) -ne 1) { [void][W]::Command($cb, 0) }
      if ([W]::Send($cb, 0x00F0, 0, 0) -ne 1) { Fail "could not check '$arg'" }
    }
    'uncheck' {
      $cb = Find-Control 'TCheckBox' $arg
      if ([W]::Send($cb, 0x00F0, 0, 0) -ne 0) { [void][W]::Command($cb, 0) }
      if ([W]::Send($cb, 0x00F0, 0, 0) -ne 0) { Fail "could not uncheck '$arg'" }
    }
    'select' {
      $hits = @()
      foreach ($c in [W]::Kids($main)) {
        if ([W]::Cls($c) -ne 'TComboBox' -or $c -eq $portCombo) { continue }
        $n = [W]::Send($c, 0x0146, 0, 0)
        for ($k = 0; $k -lt $n; $k++) { if ([W]::Item($c, $k) -eq $arg) { $hits += ,@($c, $k) } }
      }
      if ($hits.Count -ne 1) { Fail "expected one combo with item '$arg', found $($hits.Count)" }
      [void][W]::Send($hits[0][0], 0x014E, $hits[0][1], 0)
      [void][W]::Command($hits[0][0], 1)
    }
    'text' {
      $ed = @([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq 'TEdit' })
      if ($ed.Count -ne 1) { Fail "expected one TEdit, found $($ed.Count)" }
      [W]::SetText($ed[0], $arg)
    }
    'tabs' { Visit-Tabs }                                                # controls shown since the port was picked
    'wait' { Start-Sleep -Milliseconds ([int]$arg) }
    'snap' {
      $pc = @([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq 'TPageControl' })
      if ($pc.Count -eq 1) {
        $tabs = [W]::Send($pc[0], 0x1304, 0, 0)
        for ($t = 0; $t -lt $tabs; $t++) {
          [void][W]::Send($pc[0], 0x1330, $t, 0); Start-Sleep -Milliseconds 300
          [W]::Snap($main, "$OutPrefix-tab$t.png")
        }
      }
    }
    default { Fail "unknown step '$step'" }
  }
  $log.Add($step)
  Start-Sleep -Milliseconds 200
  Close-Dialogs $step
}

# 3. Dump and close.
Visit-Tabs
$memo = (@([W]::Kids($main) | Where-Object { [W]::Cls($_) -eq 'TMemo' } | ForEach-Object { [W]::Text($_) })) -join "`n----`n"
$out = [ordered]@{ port = $Port; steps = $log; dialogs = $dialogs; controls = @(Dump-All) }
$utf8 = [System.Text.UTF8Encoding]::new($false)     # no BOM
[System.IO.File]::WriteAllText("$OutPrefix-ui.json", ($out | ConvertTo-Json -Depth 5) + "`n", $utf8)
[System.IO.File]::WriteAllText("$OutPrefix-log.txt", ($memo -replace "`r`n", "`n") + "`n", $utf8)
if (-not $KeepOpen) { [void][W]::PostMessage($main, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) }
Write-Output "OK: $($log.Count) steps, $($dialogs.Count) dialogs"
