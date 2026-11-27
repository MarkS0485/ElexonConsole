param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$')]
    [string]$Version = '0.1.0'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $compiler) {
    $compiler = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (-not $compiler) {
    throw 'Install Inno Setup 6.3 or later, or add ISCC.exe to PATH.'
}

$tempRoot = [IO.DirectoryInfo]::new([IO.Path]::GetTempPath()).FullName.TrimEnd('\')
$publishDir = [IO.Path]::GetFullPath((Join-Path $tempRoot ("ElexonConsole-publish-" + [guid]::NewGuid())))
try {
    $project = Join-Path $root 'ElexonConsole\ElexonConsole.csproj'
    dotnet publish $project -c Release -r win-x64 --self-contained -o $publishDir "-p:Version=$Version" -p:IncludeRuntimeLicenceNotices=true
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

    & $compiler /Qp "/DAppVersion=$Version" "/DPublishDir=$publishDir" (Join-Path $PSScriptRoot 'ElexonConsole.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed ($LASTEXITCODE)." }
} finally {
    if ((Split-Path -Parent $publishDir) -eq $tempRoot -and (Test-Path -LiteralPath $publishDir)) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }
}
