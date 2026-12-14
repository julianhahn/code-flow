# Install the x64 desktop app and create a per-user Start menu entry.
param(
    [string]$GtkPrefix,
    [string]$Destination,
    [ValidatePattern('^[a-zA-Z0-9 +_-]+$')]
    [string]$Name = 'Code Flow',
    [string]$WindowTitle
)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT') {
    throw 'Use install-macos.sh on macOS or install-linux.sh on Linux.'
}
if (!$Destination) {
    $Destination = Join-Path (Join-Path $env:LOCALAPPDATA 'Programs') $Name
}
if (!$GtkPrefix) {
    $pkgconf = Get-Command pkgconf.exe -ErrorAction Stop
    $GtkPrefix = Split-Path (Split-Path $pkgconf.Source)
}
$bin = Join-Path (Resolve-Path -LiteralPath $GtkPrefix).Path 'bin'
$payload = Join-Path $PSScriptRoot 'payload\code-flow.exe'
$prebuilt = Test-Path -LiteralPath $payload -PathType Leaf
$required = if ($prebuilt) { @('libgtk-3-0.dll') } else { @('gcc.exe', 'pkgconf.exe', 'libgtk-3-0.dll') }
foreach ($item in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $bin $item))) {
        throw "Missing $item in $bin. Supply the MSYS2 UCRT64 prefix with -GtkPrefix."
    }
}
$target = if ($env:CARGO_TARGET_DIR) {
    [IO.Path]::GetFullPath($env:CARGO_TARGET_DIR)
} else {
    Join-Path $PSScriptRoot 'target'
}
$previous = @{}
try {
    foreach ($item in @('PATH','PKG_CONFIG','CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER')) {
        $previous[$item] = [Environment]::GetEnvironmentVariable($item)
    }
    $env:PATH = "$bin;$env:PATH"
    $env:PKG_CONFIG = Join-Path $bin 'pkgconf.exe'
    $env:CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER = Join-Path $bin 'gcc.exe'
    if (!$prebuilt) {
        cargo +stable-x86_64-pc-windows-gnu build --locked --release --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml') --target-dir $target
        if ($LASTEXITCODE -ne 0) { throw 'The native Windows build failed.' }
        $payload = Join-Path $target 'release\code-flow.exe'
    }

    $null = New-Item -ItemType Directory -Force -Path $Destination
    Copy-Item -LiteralPath $payload -Destination $Destination -Force
    $desktopClient = Join-Path $PSScriptRoot 'payload/code-flow-winforms.exe'
    if (Test-Path -LiteralPath $desktopClient -PathType Leaf) {
        Copy-Item -LiteralPath $desktopClient -Destination $Destination -Force
        $renderer = Join-Path $PSScriptRoot 'payload/code-flow-map.dll'
        if (Test-Path -LiteralPath $renderer -PathType Leaf) {
            Copy-Item -LiteralPath $renderer -Destination $Destination -Force
        }
        $null = New-Item -ItemType File -Path (Join-Path $Destination 'desktop-install') -Force
    }
    # The desktop launch gets the same Git, Node and Pi configuration as this shell.
    $settings = [ordered]@{ PATH = $env:PATH }
    foreach ($item in @('PI_CODING_AGENT_DIR','XDG_STATE_HOME','XDG_DATA_HOME','CODE_FLOW_REVIEW_ROOT','CODE_FLOW_PROTECTED_ROOT','CODE_FLOW_REPO','CODE_FLOW_ROOT','CODE_FLOW_TYPESCRIPT','CODE_FLOW_ENGINE','CODE_FLOW_ACP_EXECUTABLE')) {
        $value = [Environment]::GetEnvironmentVariable($item)
        if ($value) { $settings[$item] = $value }
    }
    if ($WindowTitle) { $settings['CODE_FLOW_WINDOW_TITLE'] = $WindowTitle }
    $settings | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Destination 'environment.json') -Encoding UTF8
    $programs = [Environment]::GetFolderPath('Programs')
    $shortcut = Join-Path $programs "$Name.lnk"
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.WorkingDirectory = (Resolve-Path -LiteralPath $Destination).Path
    if (Test-Path -LiteralPath $desktopClient -PathType Leaf) {
        $link.TargetPath = Join-Path $Destination 'code-flow-winforms.exe'
        $link.Arguments = '--desktop-launch'
    } else {
        $link.TargetPath = (Get-Command powershell.exe).Source
        $link.Arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -Command "$cfg = Get-Content -Raw -Encoding UTF8 -LiteralPath .\environment.json | ConvertFrom-Json; foreach ($p in $cfg.PSObject.Properties) { [Environment]::SetEnvironmentVariable($p.Name,$p.Value) }; Start-Process -FilePath .\code-flow.exe"'
    }
    $link.Description = 'Review pull requests by architectural flow'
    $iconExecutable = if (Test-Path -LiteralPath $desktopClient -PathType Leaf) { 'code-flow-winforms.exe' } else { 'code-flow.exe' }
    $link.IconLocation = (Join-Path $Destination $iconExecutable) + ',0'
    $link.Save()
    Write-Output $shortcut
} finally {
    foreach ($item in $previous.Keys) { [Environment]::SetEnvironmentVariable($item,$previous[$item]) }
}
