# syntax=docker/dockerfile:1
# Build from the repository root: docker build -f src/TestBank/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BankMessages/BankMessages.csproj src/BankMessages/packages.lock.json src/BankMessages/
COPY src/BankGateway/BankGateway.csproj src/BankGateway/packages.lock.json src/BankGateway/
COPY src/TestBank/TestBank.csproj src/TestBank/packages.lock.json src/TestBank/
RUN dotnet restore src/TestBank --locked-mode
COPY src/BankMessages/ src/BankMessages/
COPY src/BankGateway/ src/BankGateway/
COPY src/TestBank/ src/TestBank/
RUN dotnet publish src/TestBank --no-restore --output /app

# Chiseled: no shell and no package manager, and it runs as a user without root rights.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "TestBank.dll"]
