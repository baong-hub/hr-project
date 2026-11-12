FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore dependencies first (layer được cache khi chỉ sửa code, không sửa csproj)
COPY HR.slnx ./
COPY src/HR.API/HR.API.csproj src/HR.API/
COPY src/HR.Application/HR.Application.csproj src/HR.Application/
COPY src/HR.Domain/HR.Domain.csproj src/HR.Domain/
COPY src/HR.Infrastructure/HR.Infrastructure.csproj src/HR.Infrastructure/
RUN dotnet restore "src/HR.API/HR.API.csproj"

# Copy source & publish
COPY . .
WORKDIR "/src/src/HR.API"
RUN dotnet publish "HR.API.csproj" -c Release -o /app/publish /p:UseAppHost=false --no-restore


# Build runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8080

# curl cho healthcheck trong docker-compose; tzdata để biến TZ (giờ Việt Nam) có hiệu lực
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl tzdata \
    && rm -rf /var/lib/apt/lists/*

# Configure ASP.NET to run on port 8080
ENV ASPNETCORE_URLS=http://+:8080

# Move published artifacts to final image
COPY --from=build /app/publish .

# Upload & recording directories: thuộc user "app" (không chmod 777), chạy container với user non-root
RUN mkdir -p /app/wwwroot/uploads /app/wwwroot/recordings && chown -R $APP_UID /app/wwwroot
USER $APP_UID

ENTRYPOINT ["dotnet", "HR.API.dll"]
