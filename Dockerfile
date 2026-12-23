FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ ./src/
RUN dotnet publish src/CreditEngine.Api/CreditEngine.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/ .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "CreditEngine.Api.dll"]
