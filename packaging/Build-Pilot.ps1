# Build and export the synthetic pilot without starting a runtime container.
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Output directory must not already exist.' }

function Invoke-Checked {
    param([string] $Program, [string[]] $Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with code $LASTEXITCODE." }
}

Push-Location -LiteralPath $root
try {
    $revision = Invoke-Checked git @('rev-parse', 'HEAD')
    if (Invoke-Checked git @('status', '--porcelain')) { throw 'Build from a clean source revision.' }

    if ($env:DOCKER_HOST -or $env:DOCKER_CONTEXT) { throw 'Use the explicit, local Docker Desktop context.' }
    $context = 'desktop-linux'
    $endpoint = Invoke-Checked docker @('context', 'inspect', $context, '--format', '{{.Endpoints.docker.Host}}')
    if ($endpoint -ne 'npipe:////./pipe/dockerDesktopLinuxEngine') { throw 'Expected the local Docker Desktop Linux endpoint.' }
    $builder = Invoke-Checked docker @('buildx', 'inspect', $context)
    if (-not ($builder -match '^Driver:\s+docker\s*$')) { throw 'Expected the built-in Docker builder.' }
    $docker = @('--context', $context)
    $platform = Invoke-Checked docker ($docker + @('version', '--format', '{{.Server.Os}}/{{.Server.Arch}}'))
    if ($platform -ne 'linux/amd64') { throw 'Expected a linux/amd64 image store.' }
    $before = @(Invoke-Checked docker ($docker + @('ps', '-aq', '--no-trunc')) | Sort-Object)

    $base = 'mcr.microsoft.com/dotnet/aspnet@sha256:4244b023f263ba06f5bc03c57a18c7706b23113bd897ede5110ec30b3049625f'
    $baseInfo = Invoke-Checked docker ($docker + @('image', 'inspect', '--format', '{{json .}}', $base)) | ConvertFrom-Json
    $onBuild = $baseInfo.Config.PSObject.Properties['OnBuild']
    if ($onBuild -and $onBuild.Value) { throw 'Runtime base defines build-time instructions.' }
    $sdk = Invoke-Checked dotnet @('--version')
    $epoch = Invoke-Checked git @('show', '-s', '--format=%ct', $revision)
    $tagSuffix = $revision.Substring(0, 12)
    $projects = @(
        @{ Name = 'Safe.Service'; Role = 'service'; Definition = 'Safe.Dockerfile' },
        @{ Name = 'Safe.Probe'; Role = 'probe'; Definition = 'Probe.Dockerfile' }
    )

    $existingTags = @(Invoke-Checked docker ($docker + @('image', 'ls', '--format', '{{.Repository}}:{{.Tag}}')))
    foreach ($project in $projects) {
        if ("craft-safe-local/$($project.Role):$tagSuffix" -in $existingTags) { throw 'Output image tag already exists.' }
    }

    New-Item -ItemType Directory -Path $output | Out-Null
    $images = @()
    foreach ($project in $projects) {
        $publish = Join-Path $output $project.Role
        $source = Join-Path $root "src/$($project.Name)/$($project.Name).csproj"
        Invoke-Checked dotnet @('restore', $source, '--locked-mode') | Out-Host
        Invoke-Checked dotnet @('publish', $source, '-c', 'Release', '--no-restore', '--self-contained', 'false',
            '-p:UseAppHost=false', '-p:ContinuousIntegrationBuild=true', '-o', $publish) | Out-Host
        if ($project.Role -eq 'probe') {
            Invoke-Checked dotnet @((Join-Path $publish 'Safe.Probe.dll'), '--self-test') | Out-Host
        } else {
            Invoke-Checked dotnet @((Join-Path $publish 'Safe.Service.dll'), '--check-contract') | Out-Host
        }

        $tag = "craft-safe-local/$($project.Role):$tagSuffix"
        $definition = Join-Path $PSScriptRoot $project.Definition
        $instructions = @(Get-Content -LiteralPath $definition |
            Where-Object { $_ -match '^\s*\S' } |
            ForEach-Object { ($_ -split '\s+', 2)[0] })
        if ($instructions | Where-Object { $_ -notin @('FROM', 'WORKDIR', 'COPY', 'USER', 'ENV', 'ENTRYPOINT') }) {
            throw 'The image definition contains a build-time execution instruction.'
        }
        Invoke-Checked docker ($docker + @('buildx','build','--builder',$context,'--platform','linux/amd64',
            '--network','none','--pull=false','--load','--provenance=false','--sbom=false',
            '--build-arg',"SOURCE_DATE_EPOCH=$epoch",'--label',"org.opencontainers.image.revision=$revision",
            '--tag',$tag,'--file',$definition,$publish)) | Out-Host
        $info = Invoke-Checked docker ($docker + @('image','inspect','--format','{{json .}}',$tag)) | ConvertFrom-Json
        if ($info.Os -ne 'linux' -or $info.Architecture -ne 'amd64' -or $info.Config.User -ne '1654:1654' -or
            ($info.Config.Entrypoint -join ' ') -ne "dotnet $($project.Name).dll" -or
            $info.Config.Labels.'org.opencontainers.image.revision' -ne $revision) {
            throw 'Unexpected image platform or runtime identity.'
        }
        $configuration = $info.Id
        $descriptor = $info.PSObject.Properties['Descriptor']
        if ($descriptor -and $descriptor.Value) {
            $annotations = $descriptor.Value.PSObject.Properties['Annotations']
            if ($annotations -and $annotations.Value) {
                $configDigest = $annotations.Value.PSObject.Properties['config.digest']
                if ($configDigest) { $configuration = $configDigest.Value }
            }
        }
        $images += [ordered]@{
            role = $project.Role
            tag = $tag
            id = $info.Id
            configurationDigest = $configuration
            sizeBytes = $info.Size
            entrypoint = $info.Config.Entrypoint
            user = $info.Config.User
        }
    }

    $archive = Join-Path $output 'safe-pilot-images.tar'
    Invoke-Checked docker ($docker + @('image','save','--output',$archive) + @($images.tag))
    $after = @(Invoke-Checked docker ($docker + @('ps', '-aq', '--no-trunc')) | Sort-Object)
    if (($before -join ',') -ne ($after -join ',')) { throw 'The local container inventory changed during the build. Investigate before accepting the build.' }
    $sha = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{
        sourceRevision = $revision
        dotnetSdk = $sdk
        platform = 'linux/amd64'
        runtimeBase = $base
        sqlBase = 'mcr.microsoft.com/mssql/server@sha256:8b39805405ae65bd6342cc9e848ee8fe33f7af819b85899654610c368ebfb901'
        serviceContractCheck = 'passed'
        probeSelfTest = 'passed'
        dockerContainerInventoryUnchanged = (($before -join ',') -eq ($after -join ','))
        integrationTest = 'not run'
        images = $images
        archive = [ordered]@{
            file = 'safe-pilot-images.tar'
            sha256 = $sha
            sizeBytes = (Get-Item -LiteralPath $archive).Length
        }
    }
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output 'manifest.json') -Encoding utf8
    Invoke-Checked python @((Join-Path $PSScriptRoot 'verify_archive.py'), $output) | Out-Host
    $manifest | ConvertTo-Json -Depth 6
} finally {
    Pop-Location
}
