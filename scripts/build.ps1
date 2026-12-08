<#
.SYNOPSIS
    ElasticBreath 本地开发构建脚本（替代原根目录 #build-debug.bat / #build-release.bat）。

.DESCRIPTION
    按指定配置构建整个解决方案，可选先执行 clean 或在构建后运行单元测试。

.PARAMETER Configuration
    构建配置：Debug（默认）或 Release。

.PARAMETER Clean
    构建前先执行 dotnet clean。

.PARAMETER Test
    构建完成后运行 dotnet test。

.EXAMPLE
    .\scripts\build.ps1
    # Debug 构建

.EXAMPLE
    .\scripts\build.ps1 -Configuration Release -Clean -Test
    # 清理后 Release 构建并运行全部单元测试
#>

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$Clean,

    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

if ($Clean) {
    Write-Host "==> 清理 $Configuration 构建产物..." -ForegroundColor Cyan
    dotnet clean ElasticBreath.sln -c $Configuration -v minimal --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet clean 失败 (exit $LASTEXITCODE)"
    }
}

Write-Host "==> 构建解决方案 ($Configuration)..." -ForegroundColor Cyan
dotnet build ElasticBreath.sln -c $Configuration -v minimal --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build 失败 (exit $LASTEXITCODE)"
}

if ($Test) {
    Write-Host "==> 运行单元测试 ($Configuration)..." -ForegroundColor Cyan
    dotnet test ElasticBreath.sln -c $Configuration --no-build --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test 失败 (exit $LASTEXITCODE)"
    }
}

Write-Host "==> 完成 ($Configuration)" -ForegroundColor Green
