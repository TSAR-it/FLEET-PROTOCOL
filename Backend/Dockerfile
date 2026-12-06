FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Assets/Default.ruleset Assets/Default.ruleset
COPY Backend/FleetProtocol.Api/FleetProtocol.Api.csproj Backend/FleetProtocol.Api/
COPY Simulation/FleetProtocol.Simulation/FleetProtocol.Simulation.csproj Simulation/FleetProtocol.Simulation/
RUN dotnet restore Backend/FleetProtocol.Api
COPY Assets/Simulation/ Assets/Simulation/
COPY Assets/Range/Resources/Campaign/fleet.json Assets/Range/Resources/Campaign/galaxy.json Assets/Range/Resources/Campaign/
COPY Backend/FleetProtocol.Api/ Backend/FleetProtocol.Api/
ARG FLEET_BUILD_REVISION
RUN test -n "$FLEET_BUILD_REVISION" && dotnet publish Backend/FleetProtocol.Api --no-restore -c Release -o /app -p:SourceRevisionId="${FLEET_BUILD_REVISION}"

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "FleetProtocol.Api.dll"]
