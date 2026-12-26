# The build runs on the machine's own architecture. Its result is portable, so arm64 images need no emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props global.json ./
COPY src/MSignEmulator/MSignEmulator.csproj src/MSignEmulator/
RUN dotnet restore src/MSignEmulator
COPY src/MSignEmulator/ src/MSignEmulator/
ARG VERSION=0.0.0-dev
RUN dotnet publish src/MSignEmulator --no-restore -c Release -p:Version=$VERSION -p:UseAppHost=false -o /app
RUN mkdir /data

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The certificates and the database. Mount a volume here to keep them. 1654 is the user "app" of the base image.
COPY --from=build --chown=1654:1654 /data /data
ENV Emulator__DataPath=/data
USER 1654
EXPOSE 8443 8444
ENTRYPOINT ["dotnet", "MSignEmulator.dll"]
