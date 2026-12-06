# Built from the root of the repository : HandlerJSON runs with the engine of the connector itself
FROM debian:trixie-slim AS nsjail

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates git make g++ pkg-config bison flex \
        libprotobuf-dev protobuf-compiler libnl-route-3-dev \
    && rm -rf /var/lib/apt/lists/*

RUN git clone --depth 1 --branch 3.6 https://github.com/google/nsjail.git /nsjail \
    && make -C /nsjail -j"$(nproc)"


FROM python:3.13-slim-trixie

RUN apt-get update \
    && apt-get install -y --no-install-recommends libprotobuf32t64 libnl-route-3-200 iptables curl jq \
    && rm -rf /var/lib/apt/lists/*

COPY Connector/requirements.txt /tmp/connector-requirements.txt
RUN pip install --no-cache-dir -r /tmp/connector-requirements.txt && rm /tmp/connector-requirements.txt

COPY --from=nsjail /nsjail/nsjail /usr/local/sbin/nsjail
# The engine of the connector runs the JSON handlers (run_handlers.py imports it), without its interface
COPY Connector/src/tower_connector/__init__.py Connector/src/tower_connector/core.py /usr/local/lib/tower/tower_connector/
COPY Sandbox/jail/ /usr/local/lib/tower/
COPY Sandbox/entrypoint.sh Sandbox/server.py /opt/sandbox/

ENTRYPOINT ["/opt/sandbox/entrypoint.sh"]
