param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    dotnet restore .\SayPaste.slnx --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Dependency restore failed.' }
    if (-not $SkipTests) {
        dotnet test .\SayPaste.slnx -c Release --no-restore
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed; no package was produced.' }
    }

    $version = (Select-Xml -Path .\src\SayPaste.App\SayPaste.App.csproj -XPath '//Version').Node.InnerText
    if ($version -notmatch '^\d+\.\d+\.\d+([-.][A-Za-z0-9.]+)?$') { throw 'Invalid package version.' }
    $output = Join-Path $root "artifacts\SayPaste-$version-win-x64"
    if (Test-Path -LiteralPath $output) {
        if (-not (Test-Path -LiteralPath (Join-Path $output '.saypaste-publish'))) {
            throw "Refusing to replace an unmarked directory: $output"
        }
        if ((Get-Item -LiteralPath $output).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to replace a linked directory: $output"
        }
        Remove-Item -LiteralPath $output -Recurse -Force
    }
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $output '.saypaste-publish') | Out-Null
    dotnet publish .\src\SayPaste.App\SayPaste.App.csproj -c Release -r win-x64 --self-contained true `
        -p:RestoreLockedMode=true -p:PublishSingleFile=false -p:PublishTrimmed=false `
        -p:DebugType=None -p:DebugSymbols=false -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Portable publish failed.' }
    foreach ($relative in @(
        'runtimes\win-x86', 'runtimes\win-arm64',
        'runtimes\noavx\win-x86', 'runtimes\noavx\win-arm64', 'runtimes\noavx\linux-x64',
        'runtimes\vulkan\linux-x64'
    )) {
        $unusedRuntime = Join-Path $output $relative
        if (Test-Path -LiteralPath $unusedRuntime) {
            Remove-Item -LiteralPath $unusedRuntime -Recurse -Force
        }
    }
    $unexpectedRuntimes = @(Get-ChildItem -LiteralPath (Join-Path $output 'runtimes') -Recurse -Directory |
        Where-Object { $_.Name -notin @('win-x64', 'noavx', 'vulkan') })
    if ($unexpectedRuntimes.Count -ne 0) { throw 'Unexpected native runtime directories in the x64 package.' }

    foreach ($name in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
        Copy-Item -LiteralPath (Join-Path $root $name) -Destination $output
    }
    Copy-Item -LiteralPath (Join-Path $root 'docs') -Destination $output -Recurse
    $licenseDirectory = Join-Path $output 'licenses'
    New-Item -ItemType Directory -Path $licenseDirectory -Force | Out-Null
    $assets = Get-Content .\src\SayPaste.App\obj\project.assets.json -Raw | ConvertFrom-Json
    $packageRoots = @($assets.packageFolders.PSObject.Properties.Name)
    foreach ($library in $assets.libraries.PSObject.Properties) {
        if ($library.Value.type -ne 'package') { continue }
        foreach ($packageRoot in $packageRoots) {
            $packageDirectory = Join-Path $packageRoot ($library.Name.ToLowerInvariant() -replace '/', '\')
            if (-not (Test-Path -LiteralPath $packageDirectory)) { continue }
            Get-ChildItem -LiteralPath $packageDirectory -File |
                Where-Object { $_.Name -match '(?i)license|third.?party.*notices' } |
                ForEach-Object {
                    $prefix = $library.Name -replace '/', '-'
                    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $licenseDirectory "$prefix-$($_.Name)")
                }
        }
    }
    $runtimeConfig = Get-Content (Join-Path $output 'SayPaste.App.runtimeconfig.json') -Raw | ConvertFrom-Json
    foreach ($framework in $runtimeConfig.runtimeOptions.includedFrameworks) {
        $packageName = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
        $runtimeDirectory = $null
        foreach ($packageRoot in $packageRoots) {
            $candidate = Join-Path $packageRoot "$packageName\$($framework.version)"
            if (Test-Path -LiteralPath $candidate) {
                $runtimeDirectory = $candidate
                break
            }
        }
        if ($null -eq $runtimeDirectory) { throw "Missing runtime license source: $packageName $($framework.version)" }
        Get-ChildItem -LiteralPath $runtimeDirectory -File |
            Where-Object { $_.Name -match '(?i)license|third.?party.*notices' } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $licenseDirectory "$packageName-$($_.Name)") }
    }
    $zip = "$output.zip"
    Compress-Archive -Path "$output\*" -DestinationPath $zip -Force
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($zip))" | Set-Content -LiteralPath "$zip.sha256" -Encoding ASCII
    Write-Output "Portable application: $output"
    Write-Output "ZIP: $zip"
    Write-Output "SHA256: $hash"
} finally {
    Pop-Location
}
