FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /build
COPY src/DotnetUpgradeReporter/DotnetUpgradeReporter.csproj .
RUN dotnet restore
COPY src/DotnetUpgradeReporter/ .
RUN dotnet publish -c Release --no-restore -p:UseAppHost=false -o /app

# This image has no shell or package manager, and runs as a user without admin rights.
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled@sha256:4b36d20ce5c8478d4510d9c122decdbc449b9265784cf0c5d2f7955aefead3d0
COPY --from=build /app /app
# .NET's diagnostics need a writable folder, which a read-only container doesn't have.
ENV DOTNET_EnableDiagnostics=0
ENTRYPOINT ["dotnet", "/app/DotnetUpgradeReporter.dll"]
CMD ["/code", "--output", "/reports/upgrade-report.html"]
