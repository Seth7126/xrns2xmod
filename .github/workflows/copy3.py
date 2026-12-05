name: Build All RenoiseSong Versions

on:
  workflow_dispatch:
  push:
    branches: [ master ]

jobs:
  build:
    runs-on: windows-latest
    strategy:
      fail-fast: false
      matrix:
        version: [10, 14, 15, 21, 22, 30, 37, 4, 54, 63, 64, 65, 67, 9]

    steps:
      - name: Checkout
        uses: actions/checkout@v4

      - name: Setup MSBuild
        uses: microsoft/setup-msbuild@v2

      - name: Setup NuGet
        uses: NuGet/setup-nuget@v2

      - name: Copy Bass.Net from repo root
        run: |
          New-Item -ItemType Directory -Force -Path Xrns2XMod\libs
          Copy-Item -Force Bass.Net.dll Xrns2XMod\libs\Bass.Net.dll

      - name: Select RenoiseSong version
        if: matrix.version != 65
        run: |
          Copy-Item -Force Xrns2XMod\RenoiseSong${{ matrix.version }}.cs Xrns2XMod\RenoiseSong65.cs
          $content = Get-Content -Path Xrns2XMod\RenoiseSong65.cs -Raw
          $replaced = [System.Text.RegularExpressions.Regex]::Replace($content, 'RenoiseSong\d+', 'RenoiseSong')
          [System.IO.File]::WriteAllText("Xrns2XMod\RenoiseSong65.cs", $replaced)

      - name: Audit required types
        id: audit
        run: |
          $src = Get-Content -Path Xrns2XMod\RenoiseSong65.cs -Raw
          $types = @('RenoiseSong','GlobalSongData','SequencerTrack','SequencerMasterTrack','Pattern','RenoiseInstrument','PatternSequenceEntry','PatternPool','PatternSequence','RenoiseSongTracks','RenoiseSongInstruments')
          if ('${{ matrix.version }}' -eq '37') { $types += 'InstrumentSample' } else { $types += 'Sample' }
          $missing = @()
          $present = @()
          foreach ($t in $types) { if ($src.Contains('class ' + $t)) { $present += $t } else { $missing += $t } }
          Write-Host ("=== Version ${{ matrix.version }} type audit ===")
          Write-Host ("PRESENT: " + ($present -join ', '))
          Write-Host ("MISSING: " + ($missing -join ', '))
          $report = "compat-report-${{ matrix.version }}.txt"
          Set-Content -Path $report -Value "Version: ${{ matrix.version }}"
          Add-Content -Path $report -Value ("Present: " + ($present -join ', '))
          Add-Content -Path $report -Value ("Missing: " + ($missing -join ', '))
          Add-Content -Path $report -Value ""
          Add-Content -Path $report -Value "All classes defined in file:"
          $matches = [System.Text.RegularExpressions.Regex]::Matches($src, 'partial class (\w+)')
          foreach ($m in $matches) { Add-Content -Path $report -Value $m.Groups[1].Value }
          Add-Content -Path $env:GITHUB_OUTPUT -Value ("missing_count=" + $missing.Count)
          Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value ("| ${{ matrix.version }} | " + $missing.Count + " | " + ($missing -join ', ') + " |")

      - name: Restore NuGet packages
        run: |
          nuget restore Xrns2XMod.sln

      - name: Build solution
        id: build
        continue-on-error: true
        run: |
          $defs = 'TRACE%3B__MonoCS__'
          if ('${{ matrix.version }}' -eq '37') { $defs = 'TRACE%3B__MonoCS__%3BRENOISE_37' }
          msbuild Xrns2XMod.sln /p:Configuration=Release /p:Platform="Any CPU" /p:PlatformTarget=x64 /p:DefineConstants=$defs /p:AutoGenerateBindingRedirects=true /p:GenerateBindingRedirectsOutputType=true /nowarn:MSB3277 /m /v:m

      - name: Copy native bass dlls into output
        if: steps.build.outcome == 'success'
        run: |
          Copy-Item -Force bass.dll Xrns2XModCmd\bin\Release\bass.dll
          Copy-Item -Force bassmix.dll Xrns2XModCmd\bin\Release\bassmix.dll
          Copy-Item -Force bassflac.dll Xrns2XModCmd\bin\Release\bassflac.dll

      - name: Upload audit report
        if: always()
        uses: actions/upload-artifact@v4
        with:
          name: compat-report-${{ matrix.version }}
          path: compat-report-${{ matrix.version }}.txt

      - name: Upload artifact
        if: steps.build.outcome == 'success'
        uses: actions/upload-artifact@v4
        with:
          name: xrns2xmod-renoise-${{ matrix.version }}
          path: Xrns2XModCmd/bin/Release/
