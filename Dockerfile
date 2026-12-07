FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/AfterHoursDecline/AfterHoursDecline.csproj src/AfterHoursDecline/
RUN dotnet restore src/AfterHoursDecline/AfterHoursDecline.csproj
COPY src/ src/
RUN dotnet publish src/AfterHoursDecline/AfterHoursDecline.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
RUN mkdir /data && chown $APP_UID /data
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV AHD_DATA_DIR=/data \
    AHD_SETTINGS=/data/settings.yaml
VOLUME /data
ENTRYPOINT ["dotnet", "after-hours-decline.dll"]
CMD ["run"]
