# A tag, a PR build or a successful first runner alone cannot authorize a password release.
$ErrorActionPreference = 'Stop'
$repo = $env:GITHUB_REPOSITORY
$sha = $env:REVIEWED_COMMIT
if ($repo -notmatch '\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z' -or $sha -cnotmatch '\A[0-9a-f]{40}\z') {
    throw 'Invalid release source'
}
$runs = gh api "repos/$repo/actions/workflows/ci.yml/runs?head_sha=$sha&per_page=100" | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Cannot confirm CI history' }
$run = $runs.workflow_runs | Where-Object {
    $_.head_sha -ceq $sha -and $_.head_repository.full_name -ieq $repo -and
    $_.event -in 'push','workflow_dispatch' -and $_.head_branch -ceq 'main'
} | Sort-Object run_number -Descending | Select-Object -First 1
if (!$run -or $run.status -ne 'completed' -or $run.conclusion -ne 'success' -or
    [string]$run.id -notmatch '\A[0-9]+\z') {
    throw 'The latest CI on main for this exact commit must succeed before signing. Retry after CI completes.'
}
$result = gh api "repos/$repo/actions/runs/$($run.id)/jobs?filter=latest&per_page=100" | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Cannot confirm the two CI jobs' }
foreach ($name in 'Build & Verify (Windows x64)','Restore and rebuild on a fresh Windows VM') {
    $jobs = @($result.jobs | Where-Object { $_.name -ceq $name })
    if ($jobs.Count -ne 1 -or $jobs[0].head_sha -cne $sha -or $jobs[0].conclusion -ne 'success') {
        throw "Required Windows job missing, skipped or unsuccessful ($name)"
    }
}
Write-Host "Verified Windows CI on the reviewed commit (run $($run.id))"
