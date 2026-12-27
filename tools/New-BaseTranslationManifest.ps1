# Run after a clean reference build, before packing the next Windows setup.
# Include ONLY the resulting base-translation.json at the HNS-Plus archive root.
param([Parameter(Mandatory)][string]$ReferenceBuild, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ReferenceBuild).Path
$out = (Resolve-Path -LiteralPath $OutputDirectory).Path
$files = @(
    'build/hns/Code.pul'
    'resume-hns.ps1'
    'generated-online/base_translation_mod_awareness.json'
    'generated-online/base_translation_output.json'
    'generated-online/base_translation_sources.bin'
    'build/base-online/mkwii_base_function_ranges.json'
    'build/base-online/mkwii_base_main_text.bin'
    'build/base-online/mkwii_base_manifest.json'
    'build/base-online/mkwii_base_rel_text.bin'
)
$hashes = [ordered]@{}
foreach ($name in $files) {
    $file = Get-Item -LiteralPath (Join-Path $root $name)
    if (!$file.Length) { throw "Empty translation input or output $name" }
    $hashes[$name] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
$profile = Get-Content -Raw -LiteralPath (Join-Path $root $files[2]) | ConvertFrom-Json
if ($profile.profiles.Count -ne 1 -or $profile.profiles[0].codePulSha256 -ne $hashes['build/hns/Code.pul']) {
    throw 'The reference translation does not match Code.pul.'
}
$hashes | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'base-translation.json') -Encoding ASCII
