# Thin forwarder to Node.js unit tests for scripts/test-mods.mjs.
$ErrorActionPreference = "Stop"
$testScript = Join-Path $PSScriptRoot "test-coverage-gate.mjs"
& node --test $testScript
exit $LASTEXITCODE
