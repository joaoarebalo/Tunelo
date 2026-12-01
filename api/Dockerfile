FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY nuget.config Tunelo.sln ./
COPY src/Tunelo.Api/Tunelo.Api.csproj src/Tunelo.Api/
RUN dotnet restore src/Tunelo.Api/Tunelo.Api.csproj
COPY src/ src/
RUN dotnet publish src/Tunelo.Api/Tunelo.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Roda como usuário sem privilégios (padrão das imagens .NET, UID 1654)
USER $APP_UID
# 8080: API · 8081: ponte até o painel web dos roteadores
ENV ASPNETCORE_HTTP_PORTS=8080;8081
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "Tunelo.Api.dll"]
