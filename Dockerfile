# syntax=docker/dockerfile:1
# =============================================================================
# FlowUI - Linux Container Dockerfile (Default)
# Target Framework: .NET 10.0 (ASPNET Core Interactive Server Blazor)
# Build from repository root:
#   docker build -t FlowUI:latest -f Dockerfile .
# =============================================================================

ARG DOTNET_VERSION=10.0

# Stage 1: Restore & Publish
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

COPY ["FlowUI/FlowUI.csproj", "FlowUI/"]
RUN dotnet restore "FlowUI/FlowUI.csproj"

COPY ["FlowUI/", "FlowUI/"]
WORKDIR "/src/FlowUI"
RUN dotnet publish "FlowUI.csproj" \
    -c ${BUILD_CONFIGURATION} \
    -o /app/publish \
    /p:UseAppHost=false

# Stage 2: Runtime Image
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS final
WORKDIR /app

# Install native OpenLDAP & SASL/GSSAPI libraries required by System.DirectoryServices.Protocols on Linux
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
    libldap2 \
    libsasl2-2 \
    libsasl2-modules \
    libsasl2-modules-gssapi-mit \
    ca-certificates \
    && rm -rf /var/lib/apt/lists/*

# Default UI port and API connection settings inside container
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    FLOW_UI_PORT=5185 \
    ASPNETCORE_URLS=http://+:5185 \
    FLOW_API_HOST=http://host.docker.internal \
    FLOW_API_PORT=8080 \
    FLOW_UI_AUTH_MODE=ApiBasic

EXPOSE 5185

COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "FlowUI.dll"]