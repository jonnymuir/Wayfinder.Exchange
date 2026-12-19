# The wayfinder-exchange command line as a container, for a runner that loads an onboarding inside the
# target's network. Mount the workspace and the extract read-only, and pass the connection string through
# the environment variable --target-env names:
#
#   docker run --rm -v "$PWD:/workspace:ro" -v /secure/extract:/extract:ro -e CLUB_TARGET \
#     ghcr.io/jonnymuir/wayfinder-exchange:0.1.0 \
#     run /workspace/onboardings/juggling-club/onboarding.yaml --extract /extract --target-env CLUB_TARGET
#
# Base images are pinned by digest; Dependabot proposes updates.

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Wayfinder.Exchange.Cli -c Release -o /app

# Chiseled: no shell or package manager, and a non-root user by default. "extra" keeps ICU and time zones.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "/app/Wayfinder.Exchange.Cli.dll"]
