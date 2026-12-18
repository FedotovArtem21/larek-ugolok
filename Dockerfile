FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Larek.csproj ./
RUN dotnet restore Larek.csproj
COPY *.cs ./
COPY Pages/ Pages/
COPY wwwroot/ wwwroot/
RUN dotnet publish Larek.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=10000
ENV Game__SeparatePlayers=true
EXPOSE 10000
ENTRYPOINT ["dotnet", "Larek.dll"]
