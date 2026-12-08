FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff AS build
WORKDIR /src
COPY src/AfterHoursDecline/AfterHoursDecline.csproj src/AfterHoursDecline/
RUN dotnet restore src/AfterHoursDecline/AfterHoursDecline.csproj
COPY src/ src/
RUN dotnet publish src/AfterHoursDecline/AfterHoursDecline.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:11.0@sha256:2aab48e9619381d996363a9cdfc23d7f3b3c33a4d86f79e8c5c5b9be716ed7ab
RUN mkdir /data && chown $APP_UID /data && chmod 700 /data
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV AHD_DATA_DIR=/data \
    AHD_SETTINGS=/data/settings.yaml
VOLUME /data
ENTRYPOINT ["dotnet", "after-hours-decline.dll"]
CMD ["run"]
