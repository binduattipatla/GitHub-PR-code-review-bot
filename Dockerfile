FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ReviewBot/ReviewBot.csproj src/ReviewBot/
RUN dotnet restore src/ReviewBot/ReviewBot.csproj
COPY src/ src/
RUN dotnet publish src/ReviewBot/ReviewBot.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "ReviewBot.dll"]
