# Security policy

## Reporting a vulnerability

Please report vulnerabilities privately through
[GitHub's private vulnerability reporting](https://github.com/jonnymuir/Wayfinder.Exchange/security/advisories/new),
not in a public issue or pull request. Include the version, what an attacker can do, and the steps
to reproduce it.

This is a solo-maintained project, so reports are answered as soon as possible rather than against
a fixed timescale. Fixes are credited in the advisory unless you'd rather not be named.

## Supported versions

Only the latest release receives security fixes.

## Scope

In scope: the published `Wayfinder.Exchange*` packages and the `wayfinder-exchange` tool, including
how they read untrusted files, evaluate an onboarding's expressions, keep a run's rows on disk, serve
the local mapping workbench and expose MCP tools.

Out of scope: vulnerabilities in Wayfinder itself, which belong in
[Wayfinder's own policy](https://github.com/jonnymuir/Wayfinder/security/policy).
