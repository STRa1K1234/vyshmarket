FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props .
COPY src/VyshMarket.Contracts/VyshMarket.Contracts.csproj src/VyshMarket.Contracts/
COPY src/VyshMarket.PaymentsService/VyshMarket.PaymentsService.csproj src/VyshMarket.PaymentsService/
RUN dotnet restore src/VyshMarket.PaymentsService/VyshMarket.PaymentsService.csproj
COPY . .
RUN dotnet publish src/VyshMarket.PaymentsService/VyshMarket.PaymentsService.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet", "VyshMarket.PaymentsService.dll"]