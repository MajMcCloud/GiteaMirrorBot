# syntax=docker/dockerfile:1

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY GiteaMirrorBot/GiteaMirrorBot.csproj GiteaMirrorBot/
RUN dotnet restore GiteaMirrorBot/GiteaMirrorBot.csproj -a $TARGETARCH

COPY GiteaMirrorBot/ GiteaMirrorBot/
RUN dotnet publish GiteaMirrorBot/GiteaMirrorBot.csproj \
    -c Release -a $TARGETARCH --no-restore --self-contained false \
    -p:UseAppHost=false -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runner
WORKDIR /app
COPY --from=build /app/publish .

# /app is read-only for the non-root user, so the writable settings file lives in /data
RUN mkdir -p /data && chown $APP_UID:0 /data

ENV Http__Urls=http://0.0.0.0:5080
ENV Storage__LocalConfigFile=/data/appsettings.local.json
EXPOSE 5080
VOLUME ["/data"]
USER $APP_UID
ENTRYPOINT ["dotnet", "GiteaMirrorBot.dll"]