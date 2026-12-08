<#
.SYNOPSIS
    Removes the empty <inheritdoc /> comments that `dotnet ef migrations add` emits.

.DESCRIPTION
    EF Core scaffolds `/// <inheritdoc />` on the migration class and on Up/Down. A migration has no
    documented base member to inherit from, so the comment carries no information; XML documentation
    is generated for the solution (GenerateDocumentationFile), but CS1591 is silenced, hence deleting
    these lines is safe.

    By default every service's migration folder under src is cleaned. Run this after each
    `dotnet ef migrations add` and commit the result.

.EXAMPLE
    ./scripts/dev/tidy-migrations.ps1
#>
[CmdletBinding()]
param(
    [string[]] $MigrationsPath
)

# $PSScriptRoot is not available while parameter defaults are evaluated, so paths are built here.
if (-not $MigrationsPath -or $MigrationsPath.Count -eq 0) {
    $root = Join-Path $PSScriptRoot '..\..\src'

    $MigrationsPath = Get-ChildItem -Path $root -Directory |
        ForEach-Object {
            $candidate = Join-Path $_.FullName 'Infrastructure\Migrations'
            if (Test-Path $candidate) { $candidate }
        }
}

$pattern = '^\s*/// <inheritdoc />\s*$'
$touched = 0

foreach ($folder in $MigrationsPath) {
    $resolved = Resolve-Path -Path $folder -ErrorAction Stop

    foreach ($file in Get-ChildItem -Path $resolved -Filter '*.cs' -File) {
        $text = [System.IO.File]::ReadAllText($file.FullName)
        $lines = $text -split "`r?`n"
        $kept = $lines | Where-Object { $_ -notmatch $pattern }

        if ($kept.Count -ne $lines.Count) {
            [System.IO.File]::WriteAllText($file.FullName, ($kept -join "`r`n"))
            $removed = $lines.Count - $kept.Count
            Write-Host ("{0}: removed {1} line(s)" -f $file.Name, $removed)
            $touched++
        }
    }
}

Write-Host ("Done. Files changed: {0}" -f $touched)
