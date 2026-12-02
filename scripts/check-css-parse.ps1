# Fails when a stylesheet contains a rule the browser will silently drop because of a broken comment.
#
# The bug this catches: a CSS comment that contains the two characters "*/" in its text, for example
# "small-order-*/medium-order-*". The "*/" ends the comment early. The rest of the comment text is then
# read as part of the NEXT rule's selector, the selector is invalid, and the browser drops that whole
# rule without any error. Nothing in the build, the console or DevTools warns about it - which is how
# two components lost their grey band and top padding at once.
#
# Usage:   powershell -File scripts\check-css-parse.ps1 -Path wwwroot\css\themes\varmelast.css
# Exit:    0 when clean, 1 when a problem is found, so it can run in CI or as a pre-commit step.
#
# PowerShell, because the repo has no Python tooling and this machine's "python" is the Microsoft
# Store stub. A Python twin that needed pip's tinycss2 was deleted: nothing here can run it.

param([Parameter(Mandatory = $true)][string[]]$Path)

$failed = $false

foreach ($file in $Path) {
    $resolved = Resolve-Path $file
    $css = [System.IO.File]::ReadAllText($resolved)

    # ---- 1. strip comments the way a CSS tokenizer does: "/*" to the FIRST "*/" after it ----
    # This is the whole mechanism. Doing it any other way - matching "/*" to the LAST "*/", or to a
    # line-ending "*/" - hides the bug instead of finding it.
    $stripped = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $css.Length) {
        if ($i + 1 -lt $css.Length -and $css[$i] -eq '/' -and $css[$i + 1] -eq '*') {
            $i += 2
            while ($i -lt $css.Length) {
                if ($i + 1 -lt $css.Length -and $css[$i] -eq '*' -and $css[$i + 1] -eq '/') {
                    $i += 2
                    break
                }
                $i++
            }
            continue
        }

        [void]$stripped.Append($css[$i])
        $i++
    }

    $text = $stripped.ToString()

    # ---- 2. inspect every rule's selector (its "prelude"), including rules inside @media ----
    # A prelude is the text between the end of the previous block and this rule's "{", so it has to
    # reset at BOTH braces - that is what makes nesting work.
    $preludeStart = 0
    $preludeLine = 1
    $line = 1
    for ($j = 0; $j -lt $text.Length; $j++) {
        $ch = $text[$j]
        if ($ch -eq "`n") { $line++ }

        if ($ch -eq '{' -or $ch -eq '}') {
            if ($ch -eq '{') {
                $trimmed = ($text.Substring($preludeStart, $j - $preludeStart) -replace '\s+', ' ').Trim()

                # Comment text surviving into a selector is the signature of a comment that ended
                # early: the rest of the intended comment became part of this rule's selector.
                if ($trimmed -match '\*/' -or $trimmed -match '/\*' -or $trimmed -match '<') {
                    Write-Output ("{0}:{1}: selector contains comment text (likely a stray '*/' in the comment above): {2}" -f $resolved, $preludeLine, $trimmed.Substring(0, [Math]::Min(90, $trimmed.Length)))
                    $failed = $true
                }
            }

            $preludeStart = $j + 1
            $preludeLine = $line + 1
        }
    }
}

if (-not $failed) {
    Write-Output "OK: no rule is hidden by a broken comment"
    exit 0
}
exit 1