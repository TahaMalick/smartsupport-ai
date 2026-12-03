<#
.SYNOPSIS
  Creates the Git repository with a structured commit history and pushes it to GitHub.

.DESCRIPTION
  Commits are made with YOUR Git identity (git config user.name / user.email).
  If the GitHub CLI (gh) is installed and signed in, the GitHub repository is created for you;
  otherwise create an EMPTY repository at https://github.com/new first (no README, no .gitignore,
  no license), then run this script.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/publish-to-github.ps1
  powershell -ExecutionPolicy Bypass -File scripts/publish-to-github.ps1 -Visibility public
#>
param(
    [string]$Owner = "TahaMalick",
    [string]$Name = "smartsupport-ai",
    [ValidateSet("private", "public")][string]$Visibility = "private"
)

# Continue (not Stop): Windows PowerShell 5.1 turns native stderr output (git progress) into errors
# under Stop. Failures are detected through exit codes in Run instead.
$ErrorActionPreference = "Continue"
Set-Location (Join-Path $PSScriptRoot "..")

function Run([string]$cmd) {
    Write-Host "> $cmd" -ForegroundColor DarkGray
    Invoke-Expression $cmd
    if ($LASTEXITCODE -ne 0) { throw "Command failed: $cmd" }
}

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "Git is not installed. Install it from https://git-scm.com/download/win" }
if (-not (git config user.name) -or -not (git config user.email)) {
    throw "Set your Git identity first:`n  git config --global user.name `"Your Name`"`n  git config --global user.email `"you@example.com`""
}
if (Test-Path .git) { throw "This folder is already a Git repository. Nothing was changed." }

$trailer = "`n`nCo-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"

# One commit per architectural slice, in dependency order.
$commits = @(
    @{ Paths = @(".editorconfig", ".gitignore", "global.json", "Directory.Build.props", "Directory.Packages.props", "SmartSupport.sln", "SmartSupport.slnx", ".env.example");
       Message = "chore: solution scaffolding and repository configuration`n`n.NET 10 Clean Architecture solution (slnx + sln), central package management,`neditor and ignore rules, environment variable template." },
    @{ Paths = @("docs", "README.md");
       Message = "docs: architecture, database design, API specification and roadmap`n`nSystem and layer diagrams, multi-tenancy and auth design, ER diagram,`nendpoint specification with implementation status, phase reports." },
    @{ Paths = @("src/SmartSupport.Shared", "src/SmartSupport.Domain");
       Message = "feat(domain): entities, enums and shared API contracts`n`nTenant-scoped entities for organizations, identity, tickets, conversations,`nknowledge base, billing and analytics; ApiResponse envelope and paging." },
    @{ Paths = @("src/SmartSupport.Application");
       Message = "feat(application): use cases, validation and DTOs`n`nAuth and sessions, organizations, team and invitations, tickets with SLA,`nlive chat, notifications, analytics, billing; FluentValidation rules." },
    @{ Paths = @("src/SmartSupport.Infrastructure");
       Message = "feat(infrastructure): persistence, tenancy, identity, storage and seed data`n`nEF Core + SQL Server with tenant and soft-delete query filters, write-side`ntenant guard, JWT and refresh-token rotation, email providers, file storage,`nmock payment provider, demo data." },
    @{ Paths = @("src/SmartSupport.API");
       Message = "feat(api): REST controllers, SignalR hub, auth and middleware`n`nJWT bearer with session revocation, RBAC policies, rate limiting, global error`nhandling, Swagger, Serilog, real-time hub for chat and notifications." },
    @{ Paths = @("tests");
       Message = "test: unit and integration tests`n`nToken service, validators, tenant query filters, SLA and upload rules, and API`ntests for auth flows, tenant isolation, RBAC, tickets, chat and billing." },
    @{ Paths = @("frontend");
       Message = "feat(web): React frontend`n`nVite + React 19 + TypeScript, Tailwind design system, auth flows, dashboard,`ntickets, live chat, team, settings, billing, Super Admin and customer portal." },
    @{ Paths = @("docker-compose.yml", "scripts", ".github");
       Message = "ci: Docker Compose, developer scripts and GitHub Actions`n`nSQL Server, Redis and pgvector services, migration and verification scripts,`nCI build and test workflow." }
)

Run "git init -b main"
foreach ($c in $commits) {
    $existing = $c.Paths | Where-Object { Test-Path $_ }
    if (-not $existing) { continue }
    Run ("git add -- " + (($existing | ForEach-Object { "`"$_`"" }) -join " "))
    $msgFile = New-TemporaryFile
    Set-Content -Path $msgFile -Value ($c.Message + $trailer) -Encoding utf8
    Run "git commit --quiet -F `"$msgFile`""
    Remove-Item $msgFile
}

# Anything not covered above (should be nothing) goes into a final commit.
$rest = git status --porcelain
if ($rest) {
    Run "git add -A"
    $msgFile = New-TemporaryFile
    Set-Content -Path $msgFile -Value ("chore: remaining project files" + $trailer) -Encoding utf8
    Run "git commit --quiet -F `"$msgFile`""
    Remove-Item $msgFile
}

Write-Host "`nCommits created:" -ForegroundColor Green
git log --oneline

$remote = "https://github.com/$Owner/$Name.git"
$ghReady = $false
if (Get-Command gh -ErrorAction SilentlyContinue) {
    gh auth status *> $null
    $ghReady = ($LASTEXITCODE -eq 0)
}
if ($ghReady) {
    Run "gh repo create $Owner/$Name --$Visibility --source . --remote origin --description `"SmartSupport AI: multi-tenant AI customer support SaaS (ASP.NET Core 10, React, SignalR, RAG)`" --push"
} else {
    Run "git remote add origin $remote"
    Write-Host "`nPushing to $remote (create it first at https://github.com/new if it doesn't exist; leave it empty)..." -ForegroundColor Yellow
    Run "git push -u origin main"
}

Write-Host "`nDone: https://github.com/$Owner/$Name" -ForegroundColor Green
