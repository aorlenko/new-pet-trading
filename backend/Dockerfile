FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . ./
RUN dotnet publish TradingPets.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish/ ./
RUN mkdir /app/data && chown "$APP_UID" /app/data
USER $APP_UID
ENTRYPOINT ["dotnet", "TradingPets.Api.dll"]
