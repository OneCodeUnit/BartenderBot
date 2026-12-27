ARG APP_SOURCE=build
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY BartenderBot.csproj ./
RUN dotnet restore BartenderBot.csproj -r linux-x64 -p:ContinuousIntegrationBuild=true
COPY *.cs ./
RUN dotnet publish BartenderBot.csproj -c Release -r linux-x64 --self-contained false \
    --no-restore -p:ContinuousIntegrationBuild=true -p:UseAppHost=false -o /app/publish

FROM scratch AS ci
COPY .ci-publish/ /app/publish/

FROM ${APP_SOURCE} AS selected

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
WORKDIR /app
COPY --from=selected /app/publish ./
RUN mkdir -p /app/data && chown "$APP_UID" /app/data
USER $APP_UID
ENTRYPOINT ["dotnet", "BartenderBot.dll"]
