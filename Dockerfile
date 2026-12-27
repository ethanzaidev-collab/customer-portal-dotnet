# syntax=docker/dockerfile:1
FROM node:24-slim AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY web ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props .editorconfig ./
COPY src/Portal/Portal.csproj src/Portal/packages.lock.json src/Portal/
COPY src/ErpStandIn/ErpStandIn.csproj src/ErpStandIn/packages.lock.json src/ErpStandIn/
RUN dotnet restore src/Portal --locked-mode && dotnet restore src/ErpStandIn --locked-mode
COPY src ./src
RUN dotnet publish src/Portal -c Release -o /out/portal --no-restore \
 && dotnet publish src/ErpStandIn -c Release -o /out/erp --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS erp
RUN mkdir /data && chown $APP_UID /data
WORKDIR /app
COPY --from=build /out/erp .
USER $APP_UID
ENTRYPOINT ["dotnet", "ErpStandIn.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS portal
RUN mkdir /keys && chown $APP_UID /keys
WORKDIR /app
COPY --from=build /out/portal .
COPY --from=web /web/dist ./wwwroot
USER $APP_UID
ENTRYPOINT ["dotnet", "Portal.dll"]
