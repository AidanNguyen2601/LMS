# ---- Build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet restore src/Lms.Web/Lms.Web.csproj
RUN dotnet publish src/Lms.Web/Lms.Web.csproj -c Release -o /app --no-restore

# ---- Runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
# Font DejaVu để in chứng chỉ PDF tiếng Việt; tzdata cho múi giờ Asia/Ho_Chi_Minh; ffmpeg để chuyển video sang HLS
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core tzdata curl ffmpeg \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Thư mục dữ liệu (gắn volume) thuộc user không phải root của image .NET
RUN mkdir -p /data/files /data/keys && chown -R $APP_UID /data
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 \
    Storage__RootPath=/data/files \
    DataProtection__KeysPath=/data/keys
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s CMD curl -fs http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "Lms.Web.dll"]
