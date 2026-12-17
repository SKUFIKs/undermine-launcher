<#
.SYNOPSIS
    Applies GitHub repository settings for release tags, environments and security.

.DESCRIPTION
    Requires an authenticated `gh` CLI with admin access to the repository.

    The script is idempotent:
      - creates/updates the `release-tags` tag ruleset (creation, deletion and update
        of v* tags restricted to the release reviewer);
      - sets default GITHUB_TOKEN workflow permissions to read-only and disables
        "Allow GitHub Actions to create and approve pull requests";
      - creates `debug` and `release` environments;
      - adds tag deployment policies (`v*` for release, `v*-*` for debug);
      - adds @SKUFIKs as a required reviewer for the `release` environment;
      - enables Dependabot alerts and automated security fixes;
      - tries to enable secret scanning and push protection for public repositories.

    Optional:
      - `-RequireCodeOwnerReview` updates the existing `main` branch ruleset to
        require a code-owner review and one approval. Enable this only when the
        repository has a second maintainer; otherwise your own PRs can be blocked.

.EXAMPLE
    .\scripts\setup-github.ps1

.EXAMPLE
    .\scripts\setup-github.ps1 -RequireCodeOwnerReview
#>
[CmdletBinding()]
param(
    [string]$Repo = 'SKUFIKs/undermine-launcher',
    [long]$ReleaseReviewerId = 227003015,
    [switch]$RequireCodeOwnerReview
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw 'GitHub CLI (gh) is not installed or not on PATH.'
}

$admin = gh api "repos/$Repo" --jq '.permissions.admin' 2>$null
if ($admin -ne 'true') {
    throw "Admin access is required for $Repo."
}

function Invoke-GhJson {
    param(
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][object]$Body
    )

    $json = $Body | ConvertTo-Json -Depth 20 -Compress
    $json | gh api --method $Method $Path --input - 2>&1 | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "gh api failed: $Method $Path"
    }
}

function Get-GhJson {
    param([Parameter(Mandatory = $true)][string]$Path)
    $raw = gh api $Path 2>$null
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($raw)) {
        return $null
    }
    return $raw | ConvertFrom-Json
}

Write-Host "Configuring $Repo..." -ForegroundColor Cyan

# ---------------------------------------------------------------------------
# 1. Tag ruleset: restrict creation, deletion and update of released tags.
# ---------------------------------------------------------------------------
$rulesets = @(Get-GhJson -Path "repos/$Repo/rulesets")
$tagRuleset = $rulesets | Where-Object { $_.target -eq 'tag' -and $_.name -eq 'release-tags' } | Select-Object -First 1

$tagRulesetBody = @{
    name        = 'release-tags'
    target      = 'tag'
    enforcement = 'active'
    conditions  = @{
        ref_name = @{
            include = @('refs/tags/v*')
            exclude = @()
        }
    }
    bypass_actors = @(
        @{
            actor_id    = $ReleaseReviewerId
            actor_type  = 'User'
            bypass_mode = 'always'
        }
    )
    rules       = @(
        @{ type = 'creation' },
        @{ type = 'deletion' },
        @{ type = 'update' }
    )
}

if ($tagRuleset) {
    Write-Host 'Updating existing release-tags ruleset...'
    Invoke-GhJson -Method 'PUT' -Path "repos/$Repo/rulesets/$($tagRuleset.id)" -Body $tagRulesetBody
} else {
    Write-Host 'Creating release-tags ruleset...'
    Invoke-GhJson -Method 'POST' -Path "repos/$Repo/rulesets" -Body $tagRulesetBody
}

# ---------------------------------------------------------------------------
# 2. Default workflow permissions: read-only, no PR approval.
# ---------------------------------------------------------------------------
Write-Host 'Setting default workflow permissions to read-only...'
Invoke-GhJson -Method 'PUT' -Path "repos/$Repo/actions/permissions/workflow" -Body @{
    default_workflow_permissions      = 'read'
    can_approve_pull_request_reviews  = $false
}

# ---------------------------------------------------------------------------
# 3. Environments: debug and release.
# ---------------------------------------------------------------------------
$environmentPolicy = @{
    protected_branches     = $false
    custom_branch_policies = $true
}

Write-Host 'Creating/updating debug environment...'
Invoke-GhJson -Method 'PUT' -Path "repos/$Repo/environments/debug" -Body @{
    deployment_branch_policy = $environmentPolicy
}

Write-Host 'Creating/updating release environment (required reviewer)...'
Invoke-GhJson -Method 'PUT' -Path "repos/$Repo/environments/release" -Body @{
    reviewers = @(
        @{
            type = 'User'
            id   = $ReleaseReviewerId
        }
    )
    deployment_branch_policy = $environmentPolicy
}

function Ensure-TagPolicy {
    param(
        [Parameter(Mandatory = $true)][string]$Environment,
        [Parameter(Mandatory = $true)][string]$Pattern
    )

    $policies = Get-GhJson -Path "repos/$Repo/environments/$Environment/deployment-branch-policies"
    $exists = $false
    if ($policies -and $policies.branch_policies) {
        $exists = @($policies.branch_policies | Where-Object { $_.name -eq $Pattern }).Count -gt 0
    }
    if ($exists) {
        Write-Host "Tag policy already exists: $Environment -> $Pattern"
        return
    }

    Write-Host "Adding tag policy: $Environment -> $Pattern"
    Invoke-GhJson -Method 'POST' -Path "repos/$Repo/environments/$Environment/deployment-branch-policies" -Body @{
        name = $Pattern
        type = 'tag'
    }
}

Ensure-TagPolicy -Environment 'release' -Pattern 'v*'
Ensure-TagPolicy -Environment 'debug'   -Pattern 'v*-*'

# ---------------------------------------------------------------------------
# 4. Dependabot alerts and automated security fixes.
# ---------------------------------------------------------------------------
Write-Host 'Enabling Dependabot vulnerability alerts...'
gh api --method PUT "repos/$Repo/vulnerability-alerts" 2>&1 | Out-Null

Write-Host 'Enabling Dependabot automated security fixes...'
gh api --method PUT "repos/$Repo/automated-security-fixes" 2>&1 | Out-Null

# ---------------------------------------------------------------------------
# 5. Secret scanning / push protection (public repositories).
# ---------------------------------------------------------------------------
try {
    Write-Host 'Enabling secret scanning and push protection...'
    Invoke-GhJson -Method 'PATCH' -Path "repos/$Repo" -Body @{
        security_and_analysis = @{
            secret_scanning                = @{ status = 'enabled' }
            secret_scanning_push_protection = @{ status = 'enabled' }
        }
    }
} catch {
    Write-Warning "Secret scanning/push protection was not enabled: $($_.Exception.Message)"
    Write-Warning 'Enable them manually in Settings -> Code security (they may require GitHub Code Security for private repositories).'
}

# ---------------------------------------------------------------------------
# 6. Optional: require a code-owner review on the protected branch.
# ---------------------------------------------------------------------------
if ($RequireCodeOwnerReview) {
    $branchRuleset = $rulesets | Where-Object { $_.target -eq 'branch' -and $_.name -eq 'main' } | Select-Object -First 1
    if (-not $branchRuleset) {
        Write-Warning 'Branch ruleset "main" was not found; enable Require review from Code Owners manually.'
    } else {
        $detail = Get-GhJson -Path "repos/$Repo/rulesets/$($branchRuleset.id)"
        $rules = @($detail.rules)
        foreach ($rule in $rules) {
            if ($rule.type -eq 'pull_request') {
                $rule.parameters.require_code_owner_review = $true
                $rule.parameters.required_approving_review_count = [Math]::Max(1, [int]$rule.parameters.required_approving_review_count)
            }
        }

        Write-Host 'Requiring code-owner review on the main branch ruleset...'
        Invoke-GhJson -Method 'PUT' -Path "repos/$Repo/rulesets/$($branchRuleset.id)" -Body @{
            name        = $detail.name
            target      = $detail.target
            enforcement = $detail.enforcement
            conditions  = $detail.conditions
            rules       = $rules
            bypass_actors = @($detail.bypass_actors)
        }
    }
}

Write-Host ''
Write-Host 'GitHub settings applied.' -ForegroundColor Green
Write-Host 'Manual items still required if not already set:'
Write-Host '  - Settings -> Collaborators and teams: developers get Write, not Admin.'
Write-Host '  - release environment: add the production signing certificate/password as secrets.'
Write-Host '  - debug environment: add staging/test secrets if needed.'
Write-Host '  - Settings -> Code security: verify secret scanning/push protection and Dependabot.'
