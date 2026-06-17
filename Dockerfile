FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY LiveBoard.slnx ./
COPY src/LiveBoard.Contracts/LiveBoard.Contracts.csproj src/LiveBoard.Contracts/
COPY src/LiveBoard.Infrastructure/LiveBoard.Infrastructure.csproj src/LiveBoard.Infrastructure/
COPY src/LiveBoard.Api/LiveBoard.Api.csproj src/LiveBoard.Api/
RUN dotnet restore src/LiveBoard.Api/LiveBoard.Api.csproj

COPY src src
RUN dotnet publish src/LiveBoard.Api/LiveBoard.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "LiveBoard.Api.dll"]
