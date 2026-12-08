<#
.SYNOPSIS
    ElasticBreath 便携版打包脚本。

.DESCRIPTION
    默认先执行 Release 零警告构建与全量单元测试，再发布单文件便携版并校验产物洁净度
    （包含必须资源且无散落 .pdb/.dll），最后打包为版本号命名的 zip。
    符合 docs/DESIGN.md §9："纯便携版，不写注册表，不强制安装"。

.PARAMETER Version
    可选版本号。未指定时尝试从 csproj 读取 <Version>，再不行用日期。

.PARAMETER SkipTest
    跳过发布前的 dotnet test（仅建议本地快速试打包时使用）。

.EXAMPLE
    .\scripts\build-release.ps1
    .\scripts\build-release.ps1 -Version 1.1.0
#>

[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipTest
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

# 解析版本号
if (-not $Version) {
    $csproj = Get-Content -Raw 'ElasticBreath.App\ElasticBreath.App.csproj'
    if ($csproj -match '<Version>([^<]+)</Version>') {
        $Version = $Matches[1].Trim()
    } else {
        $Version = Get-Date -Format 'yyyy-MM-dd'
    }
}
Write-Host "==> 构建版本: $Version" -ForegroundColor Cyan

# 发布前默认跑零警告构建 + 单元测试
if (-not $SkipTest) {
    Write-Host "==> 执行 Release 零警告构建与单元测试..." -ForegroundColor Cyan
    dotnet build ElasticBreath.sln -c Release -warnaserror --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build 失败 (exit $LASTEXITCODE)"
    }
    dotnet test ElasticBreath.sln -c Release --no-build --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test 失败 (exit $LASTEXITCODE)"
    }
}

# 清理目标目录后执行单文件发布
$publishDir = Join-Path $repoRoot 'ElasticBreath.App\bin\Release\net8.0-windows\publish'
if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

Write-Host "==> 执行 dotnet publish (Portable profile)..." -ForegroundColor Cyan
dotnet publish ElasticBreath.App\ElasticBreath.App.csproj -c Release -p:PublishProfile=Portable -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败 (exit $LASTEXITCODE)"
}

# 校验必备资源与产物洁净度
$requiredFiles = @(
    'ElasticBreath.App.exe',
    'app.meta.json',
    'i18n\zh-CN.json',
    'i18n\en-US.json',
    'Resource\icon.ico'
)
foreach ($rel in $requiredFiles) {
    if (-not (Test-Path (Join-Path $publishDir $rel))) {
        throw "便携版发布缺少必需文件: $rel"
    }
}

$forbiddenFiles = @(Get-ChildItem -Path $publishDir -Recurse -File | Where-Object { $_.Extension -in '.pdb', '.dll' })
if ($forbiddenFiles.Count -gt 0) {
    throw "便携版发布目录包含多余文件: $($forbiddenFiles.Name -join ', ')"
}

# 打包
$artifactsDir = Join-Path $repoRoot 'artifacts'
New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
$zipName = "ElasticBreath-$Version-win-x64.zip"
$zipPath = Join-Path $artifactsDir $zipName

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Host "==> 打包到 $zipPath ..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

$sizeMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host "==> 完成: $zipPath ($sizeMb MB)" -ForegroundColor Green
Write-Host "    产物目录: $publishDir" -ForegroundColor Green
