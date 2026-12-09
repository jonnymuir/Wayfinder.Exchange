# Installing

Wayfinder Exchange is one tool, `wayfinder-exchange`, released in three forms. Each release is built from
one commit by [the release workflow](../.github/workflows/release.yml), and each binary and image carries
signed build provenance, so you can check what you run was built from this repository.

No release has been published yet. Until the first one, build from source:
`dotnet run --project src/Wayfinder.Exchange.Cli -- <command>`.

## The three forms

| Form | For | Needs |
|---|---|---|
| Self-contained binary, `wayfinder-exchange-<version>-<platform>` | An analyst's machine: the workbench and the MCP server | Nothing, not even .NET. macOS (`osx-arm64`, `osx-x64`), Linux (`linux-x64`, `linux-arm64`) and Windows (`win-x64`) |
| Container image, `ghcr.io/jonnymuir/wayfinder-exchange:<version>` | A runner inside the target's network, loading an onboarding | Docker, or any container runtime. `linux/amd64` and `linux/arm64` |
| dotnet tool, `dotnet tool install --global Wayfinder.Exchange.Cli` | Anyone who already has the .NET 10 runtime | .NET 10 with ASP.NET Core |

All three are the same program at the same version. A workspace pins the version it runs on
([onboarding](onboarding.md)), so install the version its `workspace.yaml` names.

## Checking a download

Each release lists `SHA256SUMS` and an SBOM (`wayfinder-exchange.spdx.json`) beside the binaries:

```bash
sha256sum --check --ignore-missing SHA256SUMS
gh attestation verify wayfinder-exchange-0.1.0-linux-x64.tar.gz --repo jonnymuir/Wayfinder.Exchange
gh attestation verify oci://ghcr.io/jonnymuir/wayfinder-exchange:0.1.0 --repo jonnymuir/Wayfinder.Exchange
```

The binaries are not signed by Apple or Microsoft, so macOS quarantines a downloaded one and Windows
SmartScreen warns. After checking the attestation, clear the quarantine on macOS with
`xattr -d com.apple.quarantine wayfinder-exchange`.

## The container image

The image holds only the .NET runtime and the tool: no shell or package manager, and it runs as a
non-root user. Mount the workspace and the extract read-only, keep the root file system read-only with a
writable `/tmp` for a run's rows, and pass the connection string through the environment variable
`--target-env` names:

```bash
docker run --rm --read-only --tmpfs /tmp \
  -v "$PWD:/workspace:ro" -v /secure/juggling-club/extract:/extract:ro -e CLUB_TARGET \
  ghcr.io/jonnymuir/wayfinder-exchange:0.1.0 \
  run /workspace/onboardings/juggling-club/onboarding.yaml --extract /extract --target-env CLUB_TARGET
```

CI runs the worked onboarding this way on every pull request, and runs the Linux binary too.
