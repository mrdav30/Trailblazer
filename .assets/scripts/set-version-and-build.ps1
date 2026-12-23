# Build and validate the four core ZIPs in artifacts/releases using NuGet dependencies.
# Usage from the repository root: pwsh -File .assets/scripts/set-version-and-build.ps1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-ReleaseOutput {
    param($Directory, $Framework, $Version, [bool]$Lean)

    $dll = Get-Item -LiteralPath (Join-Path $Directory 'Trailblazer.dll')
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($dll.FullName)
    if ($assembly.Name -ne 'Trailblazer' -or $assembly.Version.ToString() -ne $Version.AssemblySemVer -or
        $dll.VersionInfo.FileVersion -ne $Version.AssemblySemFileVer) {
        throw "Unexpected Trailblazer assembly or version in $Directory."
    }

    $deps = Get-Content -LiteralPath (Join-Path $Directory 'Trailblazer.deps.json') -Raw | ConvertFrom-Json
    $target = $deps.runtimeTarget.name
    $expected = if ($Framework -eq 'netstandard2.1') { '.NETStandard,Version=v2.1' } else { '.NETCoreApp,Version=v10.0' }
    if ($target.TrimEnd('/') -ne $expected) { throw "Expected $Framework in $Directory." }

    # Both profiles use the same assembly name. Only the core may be a project reference.
    $core = "Trailblazer/$($Version.MajorMinorPatch)"
    $libraries = $deps.libraries.PSObject.Properties
    $projects = @($libraries | Where-Object { $_.Value.type -eq 'project' })
    if ($projects.Count -ne 1 -or $projects[0].Name -ne $core -or $libraries.Name -match 'local-lsf' -or
        [bool]($libraries.Name -like 'Chronicler.MemoryPackShim/*') -ne $Lean -or
        [bool]($libraries.Name -like 'MemoryPack.Core/*') -eq $Lean) {
        throw "Unexpected core version or dependency profile in $Directory."
    }

    # CopyLocalLockFileAssemblies flattens the runtime assets into the framework directory.
    $required = 'Trailblazer.xml', 'Trailblazer.pdb'
    foreach ($library in $deps.targets.$target.PSObject.Properties) {
        if ($library.Value.PSObject.Properties['runtime']) {
            foreach ($file in $library.Value.runtime.PSObject.Properties.Name) {
                $required += [IO.Path]::GetFileName($file)
            }
        }
    }
    foreach ($file in $required) {
        if ((Get-Item -LiteralPath (Join-Path $Directory $file)).Length -eq 0) {
            throw "Empty release file $file in $Directory."
        }
    }
}

# These MSBuild properties can redirect files outside --artifacts-path.
$pathProperties = 'OutDir', 'OutputPath', 'BaseOutputPath', 'IntermediateOutputPath',
    'BaseIntermediateOutputPath', 'MSBuildProjectExtensionsPath', 'DocumentationFile',
    'RestoreOutputPath', 'ProjectAssetsFile', 'ProjectDepsFilePath'
$inheritedPaths = @(Get-ChildItem Env: | Where-Object { $_.Name -in $pathProperties })
Push-Location -LiteralPath (Join-Path $PSScriptRoot '../..')
try {
    $json = dotnet-gitversion -output json -nofetch
    if ($LASTEXITCODE -ne 0) { throw 'GitVersion failed.' }
    $version = $json | ConvertFrom-Json
    if ($version.MajorMinorPatch -notmatch '^\d+\.\d+\.\d+$' -or !$version.AssemblySemVer -or
        !$version.AssemblySemFileVer -or !$version.InformationalVersion) {
        throw 'GitVersion returned incomplete release metadata.'
    }

    foreach ($item in $inheritedPaths) {
        [Environment]::SetEnvironmentVariable($item.Name, $null, 'Process')
    }
    $buildArgs = @(
        '-p:UseLocalLsfStack=false'
        '-p:UseArtifactsOutput=true'
        '-p:UseArtifactsIntermediateOutput=true'
        '-p:GeneratePackageOnBuild=false'
        "-p:GitVersion_FullSemVer=$($version.MajorMinorPatch)"
        "-p:GitVersion_AssemblySemVer=$($version.AssemblySemVer)"
        "-p:GitVersion_AssemblySemFileVer=$($version.AssemblySemFileVer)"
        "-p:GitVersion_InformationalVersion=$($version.InformationalVersion)"
    )

    $artifacts = New-Item -ItemType Directory -Path 'artifacts' -Force
    $stage = New-Item -ItemType Directory -Path (Join-Path $artifacts.FullName ".release-$([guid]::NewGuid())")
    try {
        foreach ($config in 'Release', 'ReleaseLean') {
            $lean = $config -eq 'ReleaseLean'
            $build = Join-Path $stage.FullName $config
            dotnet build src/Trailblazer/Trailblazer.csproj -c $config --artifacts-path $build "-p:DisableMemoryPack=$lean" @buildArgs
            if ($LASTEXITCODE -ne 0) { throw "$config build failed." }

            $label = $config.ToLowerInvariant()
            foreach ($framework in 'netstandard2.1', 'net10.0') {
                $directory = Join-Path $build "bin/Trailblazer/${label}_$framework"
                Assert-ReleaseOutput $directory $framework $version $lean
                $name = "Trailblazer-v$($version.MajorMinorPatch)-$framework-$label.zip"
                [IO.Compression.ZipFile]::CreateFromDirectory($directory, (Join-Path $stage.FullName $name))
            }
        }

        # Don't replace earlier ZIPs if either build, validation or compression failed.
        $archives = @(Get-ChildItem -LiteralPath $stage.FullName -File -Filter '*.zip')
        if ($archives.Count -ne 4) { throw "Expected four archives, found $($archives.Count)." }
        $output = New-Item -ItemType Directory -Path 'artifacts/releases' -Force
        Copy-Item -LiteralPath $archives.FullName -Destination $output.FullName -Force
        Write-Host "Created four archives for v$($version.MajorMinorPatch) in $($output.FullName)"
    } finally {
        if ($stage.Parent.FullName -eq $artifacts.FullName -and $stage.Name.StartsWith('.release-')) {
            Remove-Item -LiteralPath $stage.FullName -Recurse -Force
        }
    }
} finally {
    Pop-Location
    foreach ($item in $inheritedPaths) {
        [Environment]::SetEnvironmentVariable($item.Name, $item.Value, 'Process')
    }
}
