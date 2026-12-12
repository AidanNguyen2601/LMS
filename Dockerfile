# ---- Build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet restore src/Lms.Web/Lms.Web.csproj
RUN dotnet publish src/Lms.Web/Lms.Web.csproj -c Release -o /app --no-restore

# ---- Runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
# Tuỳ chọn nặng (đặt false trong .env để image nhẹ hơn, ứng dụng tự nhận biết và tắt tính năng tương ứng):
#   INSTALL_FFMPEG       — chuyển video tải lên sang HLS
#   INSTALL_LIBREOFFICE  — xem trực tiếp Word/PowerPoint/Excel (chuyển sang PDF)
ARG INSTALL_FFMPEG=true
ARG INSTALL_LIBREOFFICE=true
# Font DejaVu/Liberation để in PDF và hiển thị tài liệu Office tiếng Việt; tzdata cho múi giờ Asia/Ho_Chi_Minh
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core fonts-liberation tzdata curl \
    && if [ "$INSTALL_FFMPEG" = "true" ]; then apt-get install -y --no-install-recommends ffmpeg; fi \
    && if [ "$INSTALL_LIBREOFFICE" = "true" ]; then apt-get install -y --no-install-recommends libreoffice-writer libreoffice-calc libreoffice-impress; fi \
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
