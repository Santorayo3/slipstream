<#
.SYNOPSIS
    Turns the Ghidra export of one program into a compilable C translation unit.

.DESCRIPTION
    The decompiled code addresses the program's memory through absolute numbers
    (16-bit real-mode linear addresses) and names every byte it touches
    (DAT_1000_5290, s_TEDIT_MAP_MAP00_DAT_1000_5dff, uRam000100d1, ...).  This script
    generates the missing declarations on top of the emulated DOS memory image:

      <out>\dos16.h    copy of src\compat\dos16.h
      <out>\<target>.h one declaration per referenced symbol:
                         #define DAT_1000_5290 (*(uint16_t *)DOS_AT(0x15290))
                         #define s_..._1000_5dff (*(char (*)[256])DOS_AT(0x15dff))
      <out>\<target>.c ALL.c with the two includes prepended

    and then runs clang in syntax-only mode, so the result is known to be valid C.
    This is the starting point for the static recompilation.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\recomp\gen-c.ps1 -Target part2
#>
param(
    [string]$Target = 'part2',
    [string]$OutDir = 'build\recomp',
    [string]$Clang = 'H:\Meine Pgoramme\MSYS2\clang64\bin\clang.exe'
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    $src = "re\decomp_all\$Target\ALL.c"
    $model = "re\model\$Target"
    if (-not (Test-Path $src)) { throw "missing $src - run tools\ghidra\run-ghidra.ps1 first" }
    $outPath = Join-Path $root (Join-Path $OutDir $Target)
    New-Item -ItemType Directory -Force -Path $outPath | Out-Null
    Copy-Item (Join-Path $root 'src\compat\dos16.h') $outPath -Force

    $text = [System.IO.File]::ReadAllText((Resolve-Path $src))
    # any function result may be used by its callers; give the void ones a 16-bit return
    $text = [regex]::Replace($text, '(?m)^void(\s+(?:__\w+\s+)?)([A-Za-z_][A-Za-z0-9_]*)\s*\(', 'undefined2$1$2(')
    # the decompiler marks code it could not represent (bytes that only look like code)
    $text = [regex]::Replace($text, '(?m)^(\s*)\.\.\.\s*$', '$1do { } while (0);')
    $text = [regex]::Replace($text, '\bunique(0x[0-9a-fA-F]+)\b', 'uniquev$1')
    # a global used as 'x = *DAT_...' holds a near pointer: cast it so the C stays valid
    $text = [regex]::Replace($text, '=\s*\*\s*(DAT_[0-9a-fA-F]{4}_[0-9a-fA-F]{4})(\s*;)', '= *(uint16_t *)$1$2')
    # identifiers must come from the code only, not from the Ghidra comments
    $code = [regex]::Replace($text, '(?s)/\*.*?\*/', '')
    $code = [regex]::Replace($code, '//[^\n]*', '')
    $code = [regex]::Replace($code, '"([^"\\]|\\.)*"', '""')
    $code = [regex]::Replace($code, "'([^'\\]|\\.)*'", "''")

    # A static variable can live in the middle of the code segment, where the analyzers
    # made a function of the same address.  The name is then used both as a function and
    # as a variable: keep the variable, rename the function.
    $dataFun = @()
    foreach ($n in ([regex]::Matches($code, '\bFUN_[0-9a-fA-F]{4}_[0-9a-fA-F]{4,6}\b') |
            ForEach-Object { $_.Value } | Sort-Object -Unique)) {
        $total = ([regex]::Matches($code, "\b$n\b")).Count
        $calls = ([regex]::Matches($code, "\b$n\s*\(")).Count
        if ($calls -lt $total) { $dataFun += $n }
    }
    $clash = $dataFun
    foreach ($c in $clash) {
        $text = [regex]::Replace($text, "\b$c\s*\(", "${c}_fn(")
        Write-Host "renamed function $c -> ${c}_fn (its address is also a variable)"
    }


    # address -> (type, size) from the model, used to type the generated declarations
    $byAddr = @{}
    foreach ($row in (Import-Csv (Join-Path $model 'globals.csv'))) {
        $a = [Convert]::ToInt64($row.addr, 16)
        $byAddr[$a] = @{ type = $row.type; size = [int]$row.size }
    }

    $skip = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($n in @(
            'auto', 'break', 'case', 'char', 'const', 'continue', 'default', 'do', 'double', 'else',
            'enum', 'extern', 'float', 'for', 'goto', 'if', 'inline', 'int', 'long', 'register',
            'return', 'short', 'signed', 'sizeof', 'static', 'struct', 'switch', 'typedef', 'union',
            'unsigned', 'void', 'volatile', 'while', 'bool', 'true', 'false',
            'uint', 'ushort', 'ulong', 'byte', 'word', 'dword', 'undefined3', '__cdecl16near', '__stdcall16near', '__stdcall16far', '__cdecl16far', '__regcall', '__far', '__near', 'sbyte', 'sshort', 'size_t', 'NULL', 'uint8_t', 'uint16_t',
            'uint32_t', 'uint64_t', 'int8_t', 'int16_t', 'int32_t', 'int64_t',
            'undefined', 'undefined1', 'undefined2', 'undefined3', 'undefined4', 'undefined6',
            'undefined8', 'code',
            'swi', 'in', 'out', 'halt_baddata',
            'CONCAT11', 'CONCAT12', 'CONCAT13', 'CONCAT14', 'CONCAT21', 'CONCAT22', 'CONCAT24',
            'CONCAT31', 'CONCAT32', 'CONCAT41', 'CONCAT42', 'CONCAT44',
            'SUB41', 'SUB42', 'SUB21', 'SUB22', 'SUB43', 'SUB84', 'SUB81', 'SUB82',
            'ZEXT12', 'ZEXT14', 'ZEXT18', 'ZEXT24', 'ZEXT28', 'ZEXT48',
            'SEXT12', 'SEXT14', 'SEXT18', 'SEXT24', 'SEXT28', 'SEXT48',
            'CARRY1', 'CARRY2', 'CARRY4', 'CARRY8', 'SCARRY1', 'SCARRY2', 'SCARRY4',
            'SBORROW1', 'SBORROW2', 'SBORROW4',
            'NAN', 'INFINITY', 'DOS_AT', 'DOS_MEM', 'DOS_MEM_SIZE'
        )) { [void]$skip.Add($n) }

    $ids = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($m in [regex]::Matches($code, '\b[A-Za-z_][A-Za-z0-9_]*\b')) { [void]$ids.Add($m.Value) }

    $declared = [System.Collections.Generic.List[string]]::new()
    $unresolved = [System.Collections.Generic.List[string]]::new()

    foreach ($id in ($ids | Sort-Object)) {
        if ($skip.Contains($id)) { continue }
        if ($id -match '^(FUN|LAB|code_r)[0-9a-fA-Fx_]' -and -not ($clash -contains $id)) { continue }
        if ($id -match '^(in|unaff|extraout|in_stack|out_stack)_') { continue }
        if ($id -match '^[a-z]Stack[0-9a-fA-F]+$') { continue }
        if ($id -match '^(uVar|iVar|bVar|cVar|sVar|pbVar|puVar|ppuVar|pvVar|pcVar|psVar|param|local|p|i|u|c|b|s)[0-9]*$') { continue }
        if ($id -match '^(uRam|iRam|cRam|sRam|bRam)[0-9a-fA-F]+$') {
            $declared.Add("#define $id (*(uint16_t *)DOS_AT(0x$($id.Substring($id.Length - 8))))")
            continue
        }
        if ($id -match '^ram0x[0-9a-fA-F]{8}$') {
            $declared.Add("#define $id (*(uint16_t *)DOS_AT(0x$($id.Substring(5))))")
            continue
        }
        if ($id -match '^register0x[0-9a-fA-F]+$') {
            # decompiler artifact: an unmodelled register used as a value
            $declared.Add("#define $id 0")
            continue
        }
        if ($id -match '^uniquev0x[0-9a-fA-F]+$') {
            # p-code temporary that came from bytes which are not really code
            $declared.Add("#define $id 0")
            continue
        }
        $addr = -1
        if ($id -match '_([0-9a-fA-F]{4})_([0-9a-fA-F]{4,6})$') {
            $addr = [Convert]::ToInt64($Matches[1], 16) * 16 + [Convert]::ToInt64($Matches[2], 16)
        }
        if ($addr -lt 0) { [void]$unresolved.Add($id); continue }

        if ($code -match "\(\*\s*$([regex]::Escape($id))\s*\)\s*\(") {
            # the program calls through this global: keep it a code pointer
            $declared.Add(("#define {0} (*(code **)DOS_AT(0x{1:x}))" -f $id, $addr))
            continue
        }

        $type = 'undefined1'; $size = 1
        if ($byAddr.ContainsKey($addr)) { $type = $byAddr[$addr].type; $size = $byAddr[$addr].size }

        if ($id -like 's_*') {
            $declared.Add(("#define {0} (*(char (*)[256])DOS_AT(0x{1:x}))" -f $id, $addr))
        }
        else {
            $ct = switch ($type) {
                'undefined2' { 'uint16_t' }
                'undefined4' { 'uint32_t' }
                'undefined8' { 'uint64_t' }
                'word'       { 'uint16_t' }
                'dword'      { 'uint32_t' }
                'pointer'    { 'uint16_t' }
                default {
                    if ($size -eq 2) { 'uint16_t' }
                    elseif ($size -eq 4) { 'uint32_t' }
                    elseif ($size -eq 8) { 'uint64_t' }
                    else { 'uint8_t' }
                }
            }
            $declared.Add(("#define {0} (*({1} *)DOS_AT(0x{2:x}))" -f $id, $ct, $addr))
        }
    }

    $hdr = Join-Path $outPath "$Target.h"
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("#ifndef TUBULAR_${Target}_H")
    $lines.Add("#define TUBULAR_${Target}_H")
    $lines.Add("/* generated by tools/recomp/gen-c.ps1 from $src */")
    $lines.Add('#include "dos16.h"')
    $lines.Add('')
    # Prototypes first: the functions call each other in address order.
    $defs = [regex]::Matches($text, '(?m)^([A-Za-z_][A-Za-z0-9_ *]*?)\b([A-Za-z_][A-Za-z0-9_]*)\s*\(([^)]*)\)\s*\{')
    $seen = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($d in $defs) {
        $name = $d.Groups[2].Value
        if (-not $seen.Add($name)) { continue }
        $lines.Add(("extern {0} {1}({2});" -f $d.Groups[1].Value.Trim(), $name, $d.Groups[3].Value))
    }
    $lines.Add('')
    foreach ($d in $declared) { $lines.Add($d) }
    $lines.Add('')
    $lines.Add('#endif')
    [System.IO.File]::WriteAllLines($hdr, $lines)

    $cfile = Join-Path $outPath "$Target.c"
    [System.IO.File]::WriteAllText($cfile, "#include `"dos16.h`"
#include `"$Target.h`"

" + $text)

    Write-Host ("declared {0} symbols, {1} unresolved" -f $declared.Count, $unresolved.Count)
    if ($unresolved.Count -gt 0) {
        Write-Host "unresolved (first 40):"
        $unresolved | Select-Object -First 40 | ForEach-Object { Write-Host "  $_" }
    }

    if (Test-Path $Clang) {
        $ErrorActionPreference = 'Continue'
        & $Clang -fsyntax-only -std=gnu89 -Wno-implicit-function-declaration -Wno-int-conversion `
            -Wno-incompatible-pointer-types -Wno-implicit-int -Wno-builtin-requires-header `
            -Wno-shift-op-parentheses -Wno-null-dereference -Wno-return-mismatch -Wno-return-type `
            -Wno-constant-conversion -Wno-pointer-to-int-cast -Wno-int-to-pointer-cast -Wno-unused-value `
            -Wno-parentheses -Wno-deprecated-non-prototype -Wno-pointer-sign `
            -Wno-tautological-constant-out-of-range-compare `
            -I $outPath $cfile 2>&1 | Select-Object -First 80
        Write-Host "clang exit=$LASTEXITCODE"
    }
    else { Write-Host "clang not found at $Clang; skipping compile check" }
}
finally { Pop-Location }
