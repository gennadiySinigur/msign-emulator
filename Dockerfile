FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props global.json ./
COPY src/MSignEmulator/MSignEmulator.csproj src/MSignEmulator/
RUN dotnet restore src/MSignEmulator
COPY src/MSignEmulator/ src/MSignEmulator/
RUN dotnet publish src/MSignEmulator --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The certificates and the database. Mount a volume here to keep them.
RUN mkdir /data && chown $APP_UID /data
ENV Emulator__DataPath=/data
USER $APP_UID
EXPOSE 8443 8444
ENTRYPOINT ["dotnet", "MSignEmulator.dll"]
