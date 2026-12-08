FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /src
COPY src/AfterHoursDecline/AfterHoursDecline.csproj src/AfterHoursDecline/
RUN dotnet restore src/AfterHoursDecline/AfterHoursDecline.csproj
COPY src/ src/
RUN dotnet publish src/AfterHoursDecline/AfterHoursDecline.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0@sha256:116e9caba2b281671b9157a5ca8d1171ec0868b5cd00272500ab13a6dc384a48
RUN mkdir /data && chown $APP_UID /data && chmod 700 /data
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV AHD_DATA_DIR=/data \
    AHD_SETTINGS=/data/settings.yaml
VOLUME /data
ENTRYPOINT ["dotnet", "after-hours-decline.dll"]
CMD ["run"]
