FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ScadaModbusHmi.Api.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://0.0.0.0:5101 \
    Historian__Path=/data/historian.db
RUN mkdir /data
VOLUME /data
EXPOSE 5101 1502 1503/udp
ENTRYPOINT ["dotnet", "ScadaModbusHmi.Api.dll"]
