# The image for building with Lispish: the .NET SDK and the lispish tool.
# The build context is the folder that holds the packed tool:
#   dotnet pack src/Lispish -c Release -o artifacts/packages -p:LispishVersion=0.2.0
#   docker build -f docker/lispish.Dockerfile --build-arg VERSION=0.2.0 artifacts/packages

# Unpacked on the machine that builds, whatever the image is for: the files are the same for every processor, and
# nothing has to be run under emulation.
FROM --platform=$BUILDPLATFORM busybox:stable AS tool
ARG VERSION
COPY lispish.${VERSION}.nupkg /package.nupkg
# A tool package holds what it runs in tools/<framework>/any.
RUN unzip -q /package.nupkg 'tools/*' -d /package \
    && mv /package/tools/*/any /lispish \
    && chmod -R a+rX /lispish

FROM mcr.microsoft.com/dotnet/sdk:11.0
LABEL org.opencontainers.image.source="https://github.com/bittercoder/lispish" \
      org.opencontainers.image.description="The .NET SDK with the lispish command" \
      org.opencontainers.image.licenses="MIT"
COPY --from=tool /lispish /opt/lispish
# In place of the launcher that the tool would have, which is built for one processor.
COPY --chmod=755 <<"EOT" /usr/local/bin/lispish
#!/bin/sh
exec dotnet /opt/lispish/Lispish.dll "$@"
EOT
WORKDIR /app
ENTRYPOINT ["lispish"]
