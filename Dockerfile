FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY PetrolQueueCalculator.csproj ./
RUN dotnet restore
COPY Program.cs ./
COPY Controllers ./Controllers
COPY Models ./Models
COPY Pages ./Pages
COPY Services ./Services
COPY wwwroot ./wwwroot
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_ENVIRONMENT=Production
CMD ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} dotnet PetrolQueueCalculator.dll"]
