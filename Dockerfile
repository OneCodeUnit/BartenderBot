FROM mcr.microsoft.com/dotnet/sdk:latest AS build
WORKDIR /src
COPY BartenderBot.csproj ./
# CI обновляет слой restore при изменении версий плавающих зависимостей.
ARG NUGET_PACKAGES_HASH
RUN dotnet restore BartenderBot.csproj -r linux-x64 -p:ContinuousIntegrationBuild=true
COPY *.cs ./
RUN dotnet publish BartenderBot.csproj -c Release -r linux-x64 --self-contained false \
    --no-restore -p:ContinuousIntegrationBuild=true -p:UseAppHost=false -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish ./
RUN mkdir -p /app/data && chown "$APP_UID" /app/data
USER $APP_UID
ENTRYPOINT ["dotnet", "BartenderBot.dll"]
