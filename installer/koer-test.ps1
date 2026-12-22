# Kontrollerer på rigtig Windows, at Kør afleverer kommandoen uændret. Kører i Windows PowerShell 5.1.
$ErrorActionPreference = 'Stop'
$null = [Reflection.Assembly]::LoadFrom((Resolve-Path 'bin/Release/net48/SmartClipboard.exe'))
function Out-Of($text, $shell) {
    $problem = $null; $asFile = $false
    $ready = [SmartClipboard.Runner]::Prepare($text, $shell, [ref]$asFile, [ref]$problem)
    if ($problem) { throw $problem }
    $p = [SmartClipboard.Runner]::StartInfo($ready, $shell, $false, $(if ($asFile) { [SmartClipboard.Runner]::ToFile($ready, $shell, "$env:TEMP\mappe med mellemrum") } else { $null }))
    if (-not (Test-Path $p.FileName)) { throw "$($p.FileName) findes ikke" }
    $p.Arguments = $p.Arguments.Replace('-NoExit ', '').Replace('/s /k ', '/s /c ')
    $p.UseShellExecute = $false; $p.RedirectStandardOutput = $true; $p.StandardOutputEncoding = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)
    $x = [Diagnostics.Process]::Start($p); $o = $x.StandardOutput.ReadToEnd(); $x.WaitForExit()
    ($o -replace "`r", '').Trim()
}
function Check($got, $want, $what) { if ($got -cne $want) { throw "FEJL: $what`nfik:      $got`nventede:  $want" }; "ok: $what" }
Check (Out-Of 'Write-Output "a b"; Write-Output ''c "d" e''' 'ps') "a b`nc `"d`" e" 'PowerShell: anførselstegn'
Check (Out-Of 'Write-Output "C:\mappe med mellemrum\"' 'ps') 'C:\mappe med mellemrum\' 'PowerShell: skråstreg før anførselstegn'
Check (Out-Of "`$a = 1..3 |`n  Where-Object { `$_ -gt 1 }`n# kommentar`n`"sum `$(`$a[0] + `$a[1])`"" 'ps') 'sum 5' 'PowerShell: flere linjer og kommentar'
Check (Out-Of '"$env:PROCESSOR_ARCHITECTURE $($PSVersionTable.PSVersion.Major)"' 'ps') "$env:PROCESSOR_ARCHITECTURE 5" 'PowerShell: 64-bit'
Check (Out-Of 'echo "a b" & echo c | findstr c' 'cmd') "`"a b`" `nc" 'CMD: anførselstegn og rør'
Check (Out-Of "rem kommentar`necho et`n`necho to" 'cmd') "et `nto" 'CMD: flere linjer'
Check (Out-Of '"%SystemRoot%\System32\where.exe" /? >nul && echo "ok"' 'cmd') '"ok"' 'CMD: sti i anførselstegn først'

$ae = [string][char]0xE6 + [char]0xF8 + [char]0xE5
Check (Out-Of "#Requires -Version 5`nparam([string]`$Navn = 'x')`nfunction Get-Ting { param(`$a) `"[`$a]`" }`nGet-Ting `$Navn`n[int][char]'$($ae[0])'" 'ps') "[x]`n230" 'PowerShell: helt script fra fil'
Check (Out-Of ((1..2000 | ForEach-Object { "`$x$_ = $_ # fyld op med tekst" }) -join "`n") 'ps') '' 'PowerShell: 2000 linjer'
Check (Out-Of "@echo off`nsetlocal`nset N=0`n:igen`nset /a N+=1`nif %N% lss 3 goto igen`nfor %%i in (a b) do echo %%i %N%" 'cmd') "a 3`nb 3" 'CMD: helt script med label og for'

# De færdige kommandoer: kan de læses af PowerShell, og findes parametrene?
$checked = 0; $unknown = @()
foreach ($h in [SmartClipboard.Finder]::All) {
    if ($h.Shell -ne 'ps') { continue }
    $values = New-Object 'System.Collections.Generic.Dictionary[string,string]'
    foreach ($f in [SmartClipboard.Fields]::In($h.Text)) { $values[$f.Name] = $(if ($f.Default) { $f.Default } elseif ($f.Name -match 'ip|gateway|dns') { '10.0.0.5' } else { 'Bo Hansen' }) }
    $text = [SmartClipboard.Fields]::Fill($h.Text, 'ps', $values)
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseInput($text, [ref]$tokens, [ref]$errors)
    if ($errors) { throw "FEJL i '$($h.Name)': $($errors[0].Message)`n$text" }
    foreach ($c in $ast.FindAll({ $args[0] -is [Management.Automation.Language.CommandAst] }, $true)) {
        $name = $c.GetCommandName(); $cmd = Get-Command $name -ErrorAction SilentlyContinue
        if (-not $cmd) { $unknown += $name; continue }
        foreach ($p in $c.CommandElements | Where-Object { $_ -is [Management.Automation.Language.CommandParameterAst] }) {
            $hit = $cmd.Parameters.Keys | Where-Object { $_ -like "$($p.ParameterName)*" }
            if (-not $hit) { throw "FEJL i '$($h.Name)': $name har ikke parameteren -$($p.ParameterName)" }
            $checked++
        }
    }
}
"ok: opskrifter, $checked parametre kontrolleret. Ikke installeret her: $(($unknown | Sort-Object -Unique) -join ', ')"
