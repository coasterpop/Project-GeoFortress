param([switch]$VifProfile, [switch]$WaitProfile, [switch]$Progressive = $true)
# GPT6: experimental real side-raster mode; owner cards, manual game controls.
$ErrorActionPreference='Stop'
# GPT6: avoid DetailedStats here: its periodic VRAM scan perturbs frame timing.
$tag=if ($Progressive) { 'side_progressive_gpt6' } else { 'side_expansion_gpt6' }
& (Join-Path $PSScriptRoot 'check_blockers_local.ps1') -SideExpansion -Progressive:$Progressive -KeepCards -Tag $tag -VifProfile:$VifProfile -Profile:$WaitProfile -VifHostProfile owncallers
