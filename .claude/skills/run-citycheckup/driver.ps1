#requires -Version 7.4
# Windows のデスクトップアプリを UI Automation と PrintWindow で操作する driver（物理マウス・キーボードは使わない）。
# 使い方: pwsh -NoProfile -File driver.ps1 <launch|tree|click|set|shot|quit> [引数...]
param(
    [Parameter(Mandatory)][ValidateSet('launch', 'tree', 'click', 'set', 'shot', 'quit')][string]$Command,
    [string]$Target,
    [string]$Value,
    [switch]$OnDesktop   # 内部用。別デスクトップの中で動いている印
)

# ── 設定欄（他のアプリへ写すときはここだけ変える） ──
$Name = 'CityCheckup'                                                  # 一時フォルダー名
$Exe = 'target/debug/cok-inspector.exe'                                # リポジトリ直下からの相対
$MainTitle = 'セーブデータ整理'                                         # 起動完了とみなすウィンドウ名（正規表現）
$Work = Join-Path $env:TEMP "run-skills\$Name"
$ProfileDir = Join-Path $Work 'profile'
$AppEnv = @{ USERPROFILE = $ProfileDir }
$Fixture = Join-Path $Work 'sample.cok'
# launch -Target empty で何も開かずに起動し、省略時は架空のセーブを開いて起動する
$AppArgs = if ($Command -eq 'launch' -and $Target -ne 'empty') { , "`"$Fixture`"" } else { @() }

# 架空の .cok: 再生成できる車 3、歩行者 5、市民 7、世帯 2、駐車中の車 4
function New-Fixture {
    function u32($v) { [BitConverter]::GetBytes([uint32]$v) }
    function Join-Bytes { $m = [IO.MemoryStream]::new(); foreach ($a in $args) { $m.Write([byte[]]$a) }; , $m.ToArray() }
    function sized([byte[]]$b) { , (Join-Bytes (u32 $b.Length) $b) }
    # 非圧縮ブロック 1 個の Zstandard フレーム。前に展開後サイズと圧縮後サイズを置く
    function frame([byte[]]$d) {
        $block = $d.Length * 8 + 1
        $z = Join-Bytes ([byte[]](0x28, 0xB5, 0x2F, 0xFD, 0xA0)) (u32 $d.Length) ([byte[]](($block -band 255), (($block -shr 8) -band 255), (($block -shr 16) -band 255))) $d
        , (Join-Bytes (u32 $d.Length) (u32 $z.Length) $z)
    }
    $types = @(   # フラグ 1 はペイロード無し
        @(1, 'Game.Vehicles.Vehicle'), @(2, 'Game.Common.Owner'), @(2, 'Game.Vehicles.PublicTransport'),
        @(1, 'Game.Creatures.Human'), @(1, 'Game.Citizens.Citizen'), @(1, 'Game.Citizens.Household'),
        @(1, 'Game.Vehicles.ParkedCar'), @(1, 'Game.Buildings.TrafficSpawner'))
    $m = [IO.MemoryStream]::new()
    $m.Write([byte[]](u32 $types.Count))
    foreach ($t in $types) { $m.Write([byte[]](sized (Join-Bytes ([byte[]]$t[0]) (sized ([Text.Encoding]::UTF8.GetBytes("$($t[1]), Game")))))) }
    $typeTable = $m.ToArray()
    $rows = @(@(1, @(7)), @(3, @(0, 1, 2)), @(5, @(3)), @(7, @(4)), @(2, @(5)), @(4, @(0, 6)))
    $m = [IO.MemoryStream]::new()
    $m.Write([byte[]](u32 $rows.Count))
    foreach ($r in $rows) { $m.Write([byte[]](sized (Join-Bytes (u32 $r[0]) (u32 $r[1].Count) @($r[1] | ForEach-Object { u32 $_ })))) }
    $archetypes = $m.ToArray()
    # 車の行: 所有者は ID 0（交通の発生元）、要求なし（-1）、ダミー交通のフラグ 0x2000
    $owner = [byte[]]::new(12)
    $car = Join-Bytes ([byte[]](255, 255, 255, 255)) (u32 0x2000) ([byte[]]::new(12))
    $transport = Join-Bytes $car $car $car
    $data = [IO.MemoryStream]::new()
    foreach ($f in (frame $typeTable), (frame (u32 0)), (frame $archetypes)) { $data.Write([byte[]]$f) }
    $empty = [byte[]]::new(8)
    foreach ($f in $empty, (frame (Join-Bytes (sized $owner) (sized $transport))), $empty, $empty, $empty, $empty) { $data.Write([byte[]]$f) }
    Add-Type -AssemblyName System.IO.Compression
    $file = [IO.File]::Create($Fixture)
    $zip = [IO.Compression.ZipArchive]::new($file, 'Create')
    $s = $zip.CreateEntry('sample.SaveGameData').Open()
    $s.Write($data.ToArray())
    $s.Dispose(); $zip.Dispose(); $file.Dispose()
}
# ── 設定欄ここまで ──

$ErrorActionPreference = 'Stop'
$Repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$StateFile = Join-Path $Work 'driver-state.json'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DesktopHost {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desktop, title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, cb2; public IntPtr r2, i, o, e; }
    [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string n, IntPtr d, IntPtr m, uint f, uint access, IntPtr sa);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string a, StringBuilder c, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref SI si, out PI pi);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    // 指定名のデスクトップ（無ければ作る）でコマンドを実行し、終了コードを返す
    public static int Run(string name, string cmd) {
        IntPtr d = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (d == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        try {
            var si = new SI { desktop = @"WinSta0\" + name }; si.cb = Marshal.SizeOf<SI>();
            PI pi;
            if (!CreateProcessW(null, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref si, out pi)) throw new System.ComponentModel.Win32Exception();
            WaitForSingleObject(pi.p, 0xFFFFFFFF);
            int code; GetExitCodeProcess(pi.p, out code);
            CloseHandle(pi.t); CloseHandle(pi.p);
            return code;
        } finally { CloseDesktop(d); }
    }
}
public static class Win {
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    // 対象 PID の可視ウィンドウを手前から順に返す
    public static IntPtr[] Windows(uint pid) {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list.ToArray();
    }
    public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
}
'@
# 本人の画面にウィンドウを出さないため、自分自身を専用の Windows デスクトップで動かし直す。起動したアプリもそこに出る
if (-not $OnDesktop) {
    New-Item -ItemType Directory -Force $Work | Out-Null
    $log = Join-Path $Work "driver-$PID.log"
    $q = { param($s) "'" + ($s -replace "'", "''") + "'" }
    if ($Command -eq 'shot' -and $Target) { $Target = [IO.Path]::GetFullPath($Target, $PWD.Path) }
    $call = "& $(& $q $PSCommandPath) $Command -OnDesktop"
    if ($PSBoundParameters.ContainsKey('Target')) { $call += " -Target $(& $q $Target)" }
    if ($PSBoundParameters.ContainsKey('Value')) { $call += " -Value $(& $q $Value)" }
    $code = "try { $call *> $(& $q $log); exit 0 } catch { `$_ | Out-String | Add-Content -LiteralPath $(& $q $log); exit 1 }"
    $b64 = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
    $exit = [DesktopHost]::Run('run-skills', "`"$PSHOME\pwsh.exe`" -NoProfile -EncodedCommand $b64")
    if (Test-Path $log) { Get-Content -LiteralPath $log; Remove-Item -LiteralPath $log }
    exit $exit
}
[void][Win]::SetProcessDpiAwarenessContext([IntPtr](-4))

function Get-AppProcess {
    if (-not (Test-Path $StateFile)) { throw 'launch していない' }
    $s = Get-Content $StateFile -Raw | ConvertFrom-Json
    $p = Get-Process -Id $s.pid -ErrorAction SilentlyContinue
    # PID の再利用に備え、開始時刻も一致した場合だけ自分が起動したプロセスとみなす
    if ($p -and $p.StartTime.Ticks -eq $s.start) { $p }
}

function Get-Elements {
    $p = Get-AppProcess
    if (-not $p) { throw 'アプリは終了している' }
    $seen = @{}
    foreach ($h in [Win]::Windows($p.Id)) {
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
        $all = @($root) + @($root.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition))
        foreach ($e in $all) {
            $key = $e.GetRuntimeId() -join '.'
            if ($seen[$key]) { continue }
            $seen[$key] = $true
            [pscustomobject]@{ Window = $h; Element = $e; Name = $e.Current.Name; Id = $e.Current.AutomationId
                Type = $e.Current.ControlType.ProgrammaticName -replace '^ControlType\.' }
        }
    }
}

# AutomationId か名前の完全一致。ウィンドウの出現待ちを兼ねて最大 15 秒探す
function Find-Element([string]$key, [switch]$Deepest) {
    $deadline = (Get-Date).AddSeconds(15)
    do {
        $hits = @(Get-Elements | Where-Object { $_.Id -ceq $key -or $_.Name -ceq $key })
        # 同じ id が入れ子で並ぶことがある（ComboBoxEx の中の Edit など）。入力は一番内側へ送る
        if ($hits) { return $(if ($Deepest) { $hits[-1] } else { $hits[0] }) }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    throw "要素が見つからない: $key（tree で確認する）"
}

switch ($Command) {
    'launch' {
        if ((Test-Path $StateFile) -and (Get-AppProcess)) { throw '起動済み。先に quit する' }
        $path = Join-Path $Repo $Exe
        if (-not (Test-Path $path)) { throw "実行ファイルが無い（先にビルドする）: $Exe" }
        # 既定フォルダーが無いとファイル選択ダイアログが「場所が利用できません」を出す
        'AppData\Local', 'AppData\Roaming', 'Desktop', 'Documents', 'Downloads' |
            ForEach-Object { New-Item -ItemType Directory -Force (Join-Path $ProfileDir $_) | Out-Null }
        New-Fixture
        # 出力をファイルへ逃がし、呼び出し元のパイプをアプリが握り続けないようにする
        $opt = @{ FilePath = $path; PassThru = $true; Environment = $AppEnv; WorkingDirectory = $Work
            RedirectStandardOutput = (Join-Path $Work 'stdout.log'); RedirectStandardError = (Join-Path $Work 'stderr.log') }
        if ($AppArgs) { $opt.ArgumentList = $AppArgs }
        $p = Start-Process @opt
        @{ pid = $p.Id; start = $p.StartTime.Ticks } | ConvertTo-Json | Set-Content $StateFile
        $deadline = (Get-Date).AddSeconds(30)
        while (-not ([Win]::Windows($p.Id) | Where-Object { [Win]::Title($_) -match $MainTitle })) {
            if ($p.HasExited) { throw "起動直後に終了した (exit $($p.ExitCode))。$Work の stderr.log を見る" }
            if ((Get-Date) -gt $deadline) { throw 'ウィンドウが出ない。quit して確認する' }
            Start-Sleep -Milliseconds 300
        }
        "launched pid=$($p.Id)"
    }
    'tree' {
        Get-Elements | Where-Object { $_.Name -or $_.Id } | ForEach-Object {
            "[{0}] {1} id='{2}' name='{3}'" -f [Win]::Title($_.Window), $_.Type, $_.Id, ($_.Name -replace '\r?\n', ' / ')
        }
    }
    'click' {
        $hit = Find-Element $Target
        $e = $hit.Element
        $obj = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$obj)) { $obj.Invoke(); "invoked: $Target" }
        elseif ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$obj)) { $obj.Toggle(); "toggled: $Target" }
        elseif ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$obj)) { $obj.Select(); "selected: $Target" }
        else {
            # Invoke できない要素は、その HWND（無ければウィンドウ）へ直接マウスメッセージを送る（カーソルは動かない）
            $h = if ($e.Current.NativeWindowHandle) { [IntPtr]$e.Current.NativeWindowHandle } else { $hit.Window }
            $r = $e.Current.BoundingRectangle
            $pt = [Win+POINT]@{ X = [int]($r.X + $r.Width / 2); Y = [int]($r.Y + $r.Height / 2) }
            [void][Win]::ScreenToClient($h, [ref]$pt)
            $l = [IntPtr](($pt.Y -shl 16) -bor ($pt.X -band 0xFFFF))
            [void][Win]::PostMessage($h, 0x0200, [IntPtr]0, $l)
            [void][Win]::PostMessage($h, 0x0201, [IntPtr]1, $l)
            [void][Win]::PostMessage($h, 0x0202, [IntPtr]0, $l)
            "posted click: $Target"
        }
    }
    'set' {
        $hit = Find-Element $Target -Deepest
        $e = $hit.Element
        $obj = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$obj)) { $obj.SetValue($Value) }
        elseif ($e.Current.NativeWindowHandle) {
            # Win32 の入力欄（ファイル選択ダイアログなど）は ValuePattern が出ないので WM_SETTEXT を送る
            [void][Win]::SendMessage([IntPtr]$e.Current.NativeWindowHandle, 0x000C, [IntPtr]0, $Value)
        }
        else { throw "値を設定できない要素: $Target" }
        "set: $Target"
    }
    'shot' {
        # shot <出力png> [ウィンドウ名の正規表現]。省略時は一番手前のウィンドウ
        $p = Get-AppProcess
        if (-not $p) { throw 'アプリは終了している' }
        $out = if ($Target) { [IO.Path]::GetFullPath($Target, $PWD.Path) } else { Join-Path $Work 'shot.png' }
        # 別デスクトップでは名前の無い入力方式の窓が手前に出るので、省略時は名前のある窓を選ぶ
        $h = [Win]::Windows($p.Id) | Where-Object { [Win]::Title($_) -and (-not $Value -or [Win]::Title($_) -match $Value) } | Select-Object -First 1
        if (-not $h) { throw '対象のウィンドウが無い' }
        $r = [Win+RECT]::new()
        [void][Win]::GetWindowRect($h, [ref]$r)
        $bmp = [System.Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $hdc = $g.GetHdc()
        $ok = [Win]::PrintWindow($h, $hdc, 2)   # 2 = PW_RENDERFULLCONTENT（GPU 描画の窓が黒くならない）
        $g.ReleaseHdc($hdc)
        $g.Dispose()
        if (-not $ok) { throw 'PrintWindow に失敗した' }
        New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
        $bmp.Save($out)
        $bmp.Dispose()
        "shot: $out ($([Win]::Title($h)))"
    }
    'quit' {
        $p = if (Test-Path $StateFile) { Get-AppProcess }
        if (-not $p) { 'not running'; return }
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(5000)) { $p.Kill($true); $p.WaitForExit() }
        Remove-Item -LiteralPath $StateFile
        "quit pid=$($p.Id)"
    }
}
