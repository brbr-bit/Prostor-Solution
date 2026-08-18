FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/Prostor.Api.csproj backend/
RUN dotnet restore backend/Prostor.Api.csproj
COPY backend/ backend/
RUN dotnet publish backend/Prostor.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
COPY data/ /app/data/
COPY db/ /app/db/
ENV ASPNETCORE_URLS=http://+:8080
ENV DATA_DIR=/app/data
ENV GENERATED_DIR=/app/generated
ENV DB_DIR=/app/db
EXPOSE 8080
HEALTHCHECK --interval=5s --timeout=5s --start-period=15s --retries=20 CMD curl -fsS http://localhost:8080/api/health || exit 1
ENTRYPOINT ["dotnet","Prostor.Api.dll"]
