FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY BartenderBot.csproj ./
RUN dotnet restore BartenderBot.csproj --force-evaluate --no-http-cache
COPY Program.cs BotOptions.cs DrinkService.cs BotCommands.cs CommandResponses.cs ConfiguredChannelCheck.cs CommandSetup.cs SafeGatewayClient.cs ./
RUN dotnet publish BartenderBot.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "BartenderBot.dll"]
