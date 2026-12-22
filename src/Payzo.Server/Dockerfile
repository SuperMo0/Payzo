# syntax=docker/dockerfile:1
# Build from the repository root: docker build -f src/Payzo.Server/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BankMessages/BankMessages.csproj src/BankMessages/packages.lock.json src/BankMessages/
COPY src/Payzo.Server/Payzo.Server.csproj src/Payzo.Server/packages.lock.json src/Payzo.Server/
RUN dotnet restore src/Payzo.Server --locked-mode
COPY src/ src/
COPY deploy/telemetry/personal-data/ deploy/telemetry/personal-data/
RUN dotnet publish src/Payzo.Server --no-restore --output /app

# Chiseled: no shell and no package manager, and it runs as a user without root rights.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Payzo.Server.dll"]
