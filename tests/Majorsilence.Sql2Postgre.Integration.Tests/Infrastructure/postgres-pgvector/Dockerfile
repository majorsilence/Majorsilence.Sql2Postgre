# PostgreSQL with pgvector (the `vector` extension), which the stock image leaves out: the PGDG
# package the image's repository already has. The package is named by the image's own PG_MAJOR:
# the image's ENV PG_VERSION overrides a build argument of that name in the classic builder
# Testcontainers uses.
ARG PG_VERSION=18
FROM postgres:${PG_VERSION}
RUN apt-get update \
    && apt-get install -y --no-install-recommends "postgresql-${PG_MAJOR}-pgvector" \
    && rm -rf /var/lib/apt/lists/*
