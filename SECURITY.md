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

In scope: the published `Wayfinder.Exchange*` packages, including how they read untrusted files,
evaluate mapping blueprints, isolate tenants and expose MCP tools.

Out of scope: the reference app and Aspire host, which are local demos that never ship, and
vulnerabilities in Wayfinder itself, which belong in
[Wayfinder's own policy](https://github.com/jonnymuir/Wayfinder/security/policy).
