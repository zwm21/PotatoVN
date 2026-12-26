#Requires -Version 7
<#
.SYNOPSIS
    只读校验自包含便携包的目录布局不变量。

.DESCRIPTION
    校验根目录必需文件、PDB 同目录、运行期数据依赖、根目录无 *.winmd 残留，
    以及不存在除 zh-CN / en-us / ja-JP 之外只含 *.mui 文件的冗余语言目录。
    脚本不修改或删除任何文件。

.PARAMETER Target
    发布目录（含 GalgameManager.exe 的那个目录）。
#>
param(
    [Parameter(Mandatory = $true)][string]$Target
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Target -PathType Container)) {
    throw "目标目录不存在: $Target"
}
$root = (Resolve-Path -LiteralPath $Target).Path
$errors = [System.Collections.Generic.List[string]]::new()

$requiredFiles = @(
    'GalgameManager.exe'
    'GalgameManager.dll'
    'GalgameManager.deps.json'
    'GalgameManager.runtimeconfig.json'
    'appsettings.json'
    'Microsoft.WindowsAppRuntime.dll'
    'resources.pri'
    'Microsoft.Graphics.Imaging.Projection.dll'
)
foreach ($name in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) {
        $errors.Add("缺少根目录必需文件: $name")
    }
}

$requiredPdbs = @(
    'GalgameManager.pdb'
    'GalgameManager.Core.pdb'
    'GalgameManager.WinApp.Base.pdb'
)
foreach ($name in $requiredPdbs) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) {
        $errors.Add("缺少根目录 PDB（必须与程序集同目录）: $name")
    }
}

$dataDependency = [System.IO.Path]::Combine($root, 'Assets', 'Data', 'vn_mapper.db')
if (-not (Test-Path -LiteralPath $dataDependency -PathType Leaf)) {
    $errors.Add('缺少运行期数据依赖: Assets/Data/vn_mapper.db')
}

$winmdFiles = @(Get-ChildItem -LiteralPath $root -File -Force | Where-Object { $_.Extension -ieq '.winmd' })
if ($winmdFiles.Count -gt 0) {
    $errors.Add("根目录残留 *.winmd 文件: $($winmdFiles.Name -join ', ')")
}

$allowedLanguages = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($lang in @('zh-CN', 'en-us', 'ja-JP')) {
    [void]$allowedLanguages.Add($lang)
}
$extraLanguageDirs = [System.Collections.Generic.List[string]]::new()
foreach ($dir in @(Get-ChildItem -LiteralPath $root -Directory -Force)) {
    if ($allowedLanguages.Contains($dir.Name)) { continue }
    $children = @(Get-ChildItem -LiteralPath $dir.FullName -Force)
    if ($children.Count -eq 0) { continue }
    if (@($children | Where-Object { $_.PSIsContainer }).Count -gt 0) { continue }
    $muiFiles = @($children | Where-Object { -not $_.PSIsContainer -and $_.Extension -ieq '.mui' })
    if ($muiFiles.Count -ne $children.Count) { continue }
    $extraLanguageDirs.Add($dir.Name)
}
if ($extraLanguageDirs.Count -gt 0) {
    $errors.Add("存在多余纯 .mui 语言目录: $($extraLanguageDirs -join ', ')")
}

if ($errors.Count -gt 0) {
    Write-Host "便携包布局校验失败: $root"
    foreach ($err in $errors) {
        Write-Host "  - $err"
    }
    throw "便携包布局校验失败，共 $($errors.Count) 项"
}

Write-Host "便携包布局校验通过: $root"
Write-Host "  必需文件 $($requiredFiles.Count) 项、PDB $($requiredPdbs.Count) 项、vn_mapper.db、winmd 与语言目录检查均通过"
