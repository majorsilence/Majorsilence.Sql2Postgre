# PostgreSQL with pgaudit, which the stock image leaves out: the PGDG package the image's
# repository already has. pgaudit is loaded at start (shared_preload_libraries), which the test
# passes as a server option.
# The package is named by the image's own PG_MAJOR: the image's ENV PG_VERSION (16.16-1.pgdg13+1)
# overrides a build argument of that name in the classic builder Testcontainers uses.
ARG PG_VERSION=18
FROM postgres:${PG_VERSION}
RUN apt-get update \
    && apt-get install -y --no-install-recommends "postgresql-${PG_MAJOR}-pgaudit" \
    && rm -rf /var/lib/apt/lists/*
