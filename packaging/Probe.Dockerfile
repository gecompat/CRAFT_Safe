FROM mcr.microsoft.com/dotnet/aspnet@sha256:4244b023f263ba06f5bc03c57a18c7706b23113bd897ede5110ec30b3049625f
WORKDIR /app
COPY . /app/
USER 1654:1654
ENTRYPOINT ["dotnet", "Safe.Probe.dll"]
