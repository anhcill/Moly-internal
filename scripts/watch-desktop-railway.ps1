param(
    [string]$ApiBaseUrl
)

& (Join-Path $PSScriptRoot "..\MOLY-Watch-Production.cmd") $ApiBaseUrl
