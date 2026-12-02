FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["SmartAdvisor.Web/SmartAdvisor.Web.csproj", "SmartAdvisor.Web/"]
COPY ["SmartAdvisor.Core/SmartAdvisor.Core.csproj", "SmartAdvisor.Core/"]
RUN dotnet restore "SmartAdvisor.Web/SmartAdvisor.Web.csproj"
COPY . .
WORKDIR "/src/SmartAdvisor.Web"
RUN dotnet publish "SmartAdvisor.Web.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:10000
EXPOSE 10000
ENTRYPOINT ["dotnet", "SmartAdvisor.Web.dll"]
