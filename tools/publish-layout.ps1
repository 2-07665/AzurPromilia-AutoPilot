#Requires -Version 7.4
# Moves the .NET runtime of a self-contained publish from the root into runtime/
# and rewrites APAP-NEXT.deps.json so the host still finds it. hostfxr.dll and
# hostpolicy.dll are also kept next to APAP-NEXT.exe, because the apphost loads
# them before it reads the dependency list. Framework resource folders (cs, de,
# ... zh-Hant) move into runtime/ and are listed under the runtime pack so they
# stay resolvable from there. A staged child session host moves into runtime/ as
# well: its pinned deps.json resolves the same runtime files relative to its own
# directory.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
$folder = (Get-Item -LiteralPath $Path).FullName
$depsFile = Join-Path $folder 'APAP-NEXT.deps.json'
if (!(Test-Path -LiteralPath $depsFile -PathType Leaf)) { throw "缺少 APAP-NEXT.deps.json：$folder" }
$runtime = Join-Path $folder 'runtime'
if (Test-Path -LiteralPath $runtime) { throw "运行时目录已存在：$runtime" }

$options = [Text.Json.JsonSerializerOptions]::new()
$options.WriteIndented = $true
$options.NewLine = "`r`n"
$deps = [Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($depsFile))

$packs = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($library in $deps['libraries'].AsObject()) {
    if ($library.Value['type'].ToString() -ceq 'runtimepack') { [void]$packs.Add($library.Key) }
}
if ($packs.Count -eq 0) { throw 'APAP-NEXT.deps.json 中没有 .NET 运行时包' }

# The SDK copies framework resource assemblies into culture folders without
# listing them in deps.json. Only folders holding nothing else are treated as
# framework resources.
$owner = @{}
foreach ($target in $deps['targets'].AsObject()) {
    foreach ($name in $packs) {
        if (!$target.Value.AsObject().ContainsKey($name)) { continue }
        $runtimeAssets = $target.Value[$name]['runtime']
        if ($null -eq $runtimeAssets) { continue }
        foreach ($asset in $runtimeAssets.AsObject()) {
            $owner[[IO.Path]::GetFileNameWithoutExtension($asset.Key)] = $name
        }
    }
}
foreach ($directory in Get-ChildItem -LiteralPath $folder -Directory) {
    $files = @(Get-ChildItem -LiteralPath $directory.FullName -Recurse -File -Force)
    if ($files.Count -eq 0 -or @($files | Where-Object { $_.Name -notlike '*.resources.dll' }).Count -gt 0) { continue }
    foreach ($file in $files) {
        $assembly = $file.Name -replace '\.resources\.dll$', ''
        $name = $owner[$assembly]
        if (!$name) { throw "找不到资源文件所属的运行时包：$($file.FullName)" }
        $relative = [IO.Path]::GetRelativePath($directory.FullName, $file.FullName).Replace('\', '/')
        foreach ($target in $deps['targets'].AsObject()) {
            $pack = $target.Value.AsObject()[$name]
            if ($null -eq $pack) { continue }
            if ($null -eq $pack['resources']) { $pack['resources'] = [Text.Json.Nodes.JsonObject]::new() }
            $locale = [Text.Json.Nodes.JsonObject]::new()
            $locale['locale'] = $directory.Name
            $pack['resources']["$($directory.Name)/$relative"] = $locale
        }
    }
}

$assets = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($target in $deps['targets'].AsObject()) {
    $libraries = $target.Value.AsObject()
    foreach ($name in $packs) {
        if (!$libraries.ContainsKey($name)) { continue }
        $pack = $libraries[$name].AsObject()
        foreach ($sectionName in 'runtime', 'native', 'resources') {
            if (!$pack.ContainsKey($sectionName)) { continue }
            $section = $pack[$sectionName].AsObject()
            $renamed = [Text.Json.Nodes.JsonObject]::new()
            foreach ($asset in $section) {
                if ($asset.Key.StartsWith('runtime/')) { throw "依赖清单已包含运行时目录：$($asset.Key)" }
                $renamed["runtime/$($asset.Key)"] = $asset.Value?.DeepClone()
                [void]$assets.Add($asset.Key)
            }
            $pack[$sectionName] = $renamed
        }
    }
}
if ($assets.Count -eq 0) { throw 'APAP-NEXT.deps.json 中没有 .NET 运行时文件' }

foreach ($asset in $assets) {
    $source = Join-Path $folder $asset
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "缺少运行时文件：$asset" }
    $target = Join-Path $runtime $asset
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Move($source, $target)
}
# Locale folders only held runtime resource assemblies; remove the empty shell.
$directories = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($asset in $assets) {
    $directory = [IO.Path]::GetDirectoryName((Join-Path $folder $asset))
    while ($directory.Length -gt $folder.Length) {
        [void]$directories.Add($directory)
        $directory = [IO.Path]::GetDirectoryName($directory)
    }
}
foreach ($directory in ($directories | Sort-Object Length -Descending)) {
    if ([IO.Directory]::GetFileSystemEntries($directory).Length -eq 0) { [IO.Directory]::Delete($directory) }
}

foreach ($name in 'hostfxr.dll', 'hostpolicy.dll') {
    Copy-Item -LiteralPath (Join-Path $runtime $name) -Destination (Join-Path $folder $name)
}

$hosts = @(Get-ChildItem -LiteralPath $folder -File -Filter 'apap_child_session_host.*')
if ($hosts.Count -gt 0) {
    foreach ($file in $hosts) { [IO.File]::Move($file.FullName, (Join-Path $runtime $file.Name)) }
    # The child host resolves this package asset from its own directory.
    Copy-Item -LiteralPath (Join-Path $folder 'System.ServiceProcess.ServiceController.dll') -Destination $runtime
}

[IO.File]::WriteAllText($depsFile, $deps.ToJsonString($options), [Text.UTF8Encoding]::new($false))
Write-Host "已将 $($assets.Count) 个 .NET 运行时文件归入 runtime/"
