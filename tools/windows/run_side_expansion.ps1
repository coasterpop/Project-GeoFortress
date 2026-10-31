param([switch]$VifProfile, [switch]$WaitProfile, [switch]$Progressive = $true)
# Experimental real side-raster mode; owner cards, manual game controls.
$ErrorActionPreference='Stop'
# Avoid DetailedStats here: its periodic VRAM scan perturbs frame timing.
$tag=if ($Progressive) { 'side_progressive' } else { 'side_expansion' }
& (Join-Path $PSScriptRoot 'check_blockers_local.ps1') -SideExpansion -Progressive:$Progressive -KeepCards -Tag $tag -VifProfile:$VifProfile -Profile:$WaitProfile -VifHostProfile owncallers
