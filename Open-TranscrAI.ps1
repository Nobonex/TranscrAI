[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$sdkRoot = Join-Path $PSScriptRoot '.dotnet'
$solution = Join-Path $PSScriptRoot 'TranscrAI.slnx'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere -PathType Leaf)) {
    throw 'Visual Studio Installer ontbreekt. Zie README.md voor bouwen via de terminal.'
}

$visualStudio = & $vswhere -latest -prerelease -find 'Common7\IDE\devenv.exe' | Select-Object -First 1
if (!$visualStudio) {
    throw 'Geen Visual Studio-installatie gevonden. Zie README.md voor bouwen via de terminal.'
}

$start = [System.Diagnostics.ProcessStartInfo]::new($visualStudio, ('"{0}"' -f $solution))
$start.UseShellExecute = $false
if (Test-Path -LiteralPath (Join-Path $sdkRoot 'dotnet.exe') -PathType Leaf) {
    $start.EnvironmentVariables['DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR'] = $sdkRoot
}

if ($PSCmdlet.ShouldProcess($solution, 'Openen in Visual Studio')) {
    $process = [System.Diagnostics.Process]::Start($start)
    if ($process) { $process.Dispose() }
}
