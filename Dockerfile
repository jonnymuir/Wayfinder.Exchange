# The wayfinder-exchange command line as a container, for a runner that loads an onboarding inside the
# target's network. Mount the workspace and the extract read-only, and pass the connection string through
# the environment variable --target-env names:
#
#   docker run --rm -v "$PWD:/workspace:ro" -v /secure/extract:/extract:ro -e CLUB_TARGET \
#     ghcr.io/jonnymuir/wayfinder-exchange:0.1.0 \
#     run /workspace/onboardings/juggling-club/onboarding.yaml --extract /extract --target-env CLUB_TARGET
#
# Base images are pinned by digest; Dependabot proposes updates.

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Wayfinder.Exchange.Cli -c Release -o /app

# Chiseled: no shell or package manager, and a non-root user by default. "extra" keeps ICU and time zones.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:ec3eec864c197dc642d95cb0c5439cf4c8b8b2d12a1de3d93438580f3dace63e
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "/app/Wayfinder.Exchange.Cli.dll"]
