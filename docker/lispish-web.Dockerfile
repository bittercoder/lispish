# The image for running a program that serves HTTP: the ASP.NET Core runtime and lispish-web, with the program in /app.
# The build context is the folder that holds the packed tool:
#   dotnet pack src/Lispish.Web -c Release -o artifacts/packages -p:LispishVersion=0.2.0 -p:LispishReadyToRun=true
#   docker build -f docker/lispish-web.Dockerfile --build-arg VERSION=0.2.0 artifacts/packages

# DOTNET is 11.0, or 10.0 for the images tagged -net10.0.
ARG DOTNET=11.0

# Unpacked on the machine that builds, as in lispish.Dockerfile.
FROM --platform=$BUILDPLATFORM busybox:stable AS tool
ARG VERSION
ARG TARGETARCH
ARG DOTNET
COPY lispish-web.linux-x64.${VERSION}.nupkg /amd64.nupkg
COPY lispish-web.linux-arm64.${VERSION}.nupkg /arm64.nupkg
# A tool package for one platform holds a build for each framework in tools/<framework>/<platform>.
RUN unzip -q "/$TARGETARCH.nupkg" "tools/net$DOTNET/*" -d /package \
    && mv /package/tools/net$DOTNET/linux-* /lispish-web \
    && chmod -R a+rX /lispish-web

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET}
LABEL org.opencontainers.image.source="https://github.com/bittercoder/lispish" \
      org.opencontainers.image.description="lispish-web on the ASP.NET Core runtime" \
      org.opencontainers.image.licenses="MIT"
COPY --from=tool /lispish-web /opt/lispish-web
# A script, as unzip leaves the package's own launcher without the right to run.
COPY --chmod=755 <<"EOT" /usr/local/bin/lispish-web
#!/bin/sh
exec dotnet /opt/lispish-web/lispish-web.dll "$@"
EOT
WORKDIR /app
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["lispish-web"]
