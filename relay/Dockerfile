# The MusicApp relay as a container image.
#
# It only copies the already-built distribution onto a Java runtime, so building for several CPU
# architectures needs no cross-compiling: the jars are the same everywhere.
#
#   ./gradlew :relay:installDist
#   docker build -t musicapp-relay relay/
#   docker run -d --name musicapp-relay -p 8443:8443 -v musicapp-relay:/data \
#     -e MUSICAPP_RELAY_ADDRESSES=relay.example.com:8443 musicapp-relay
#   docker exec musicapp-relay musicapp-relay pair
#
# MUSICAPP_RELAY_ADDRESSES matters: inside a container the relay cannot know which address other
# devices reach it on, so tell it (host:port, comma separated).
FROM eclipse-temurin:17-jre

# A fixed, unprivileged user so file ownership on the /data volume is predictable.
RUN useradd --system --uid 10001 --home-dir /data --shell /usr/sbin/nologin musicapp \
    && mkdir -p /data \
    && chown 10001:10001 /data

COPY build/install/musicapp-relay /opt/musicapp-relay
RUN ln -s /opt/musicapp-relay/bin/musicapp-relay /usr/local/bin/musicapp-relay

ENV MUSICAPP_RELAY_DATA=/data
VOLUME /data
EXPOSE 8443
USER 10001:10001

# Healthy while the TLS port accepts connections (no curl in the image).
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/${MUSICAPP_RELAY_PORT:-8443}' || exit 1

ENTRYPOINT ["musicapp-relay"]
CMD ["serve"]
