-- sql2pg: phase Schemas

-- sql2pg:object Schema mssql_compat status=Converted
CREATE SCHEMA IF NOT EXISTS mssql_compat;

-- sql2pg: phase Compat

-- sql2pg:object Function mssql_compat.graph status=Converted
-- SQL Server graph tables (CREATE TABLE … AS NODE | AS EDGE). A node's $node_id, an edge's
-- $edge_id and the $from_id and $to_id of the nodes it joins are JSON text, as SQL Server shows
-- them: {"type":"node","schema":"dbo","table":"Person","id":0}. graph_tables lists each converted
-- node and edge table by its SQL Server name and its PostgreSQL one; an id names the SQL Server
-- table, and is accepted when the table is listed (any case, keys in any order, as SQL Server
-- reads them) and written back in that form.
CREATE TABLE IF NOT EXISTS mssql_compat.graph_tables (
    source_schema text NOT NULL,
    source_name text NOT NULL,
    is_edge boolean NOT NULL,
    target_schema text NOT NULL,
    target_name text NOT NULL,
    PRIMARY KEY (source_schema, source_name)
);

-- Lists a converted node or edge table (run by the converted CREATE TABLE).
CREATE OR REPLACE FUNCTION mssql_compat.graph_register(kind text, source_schema text, source_name text, target_schema text, target_name text)
RETURNS void LANGUAGE sql AS $$
    INSERT INTO mssql_compat.graph_tables AS g (source_schema, source_name, is_edge, target_schema, target_name)
    VALUES (source_schema, source_name, kind = 'edge', target_schema, target_name)
    ON CONFLICT (source_schema, source_name) DO UPDATE
        SET is_edge = excluded.is_edge, target_schema = excluded.target_schema, target_name = excluded.target_name;
$$;

-- An id as SQL Server writes it.
CREATE OR REPLACE FUNCTION mssql_compat.graph_format(kind text, source_schema text, source_name text, id bigint)
RETURNS text LANGUAGE sql IMMUTABLE AS $$
    SELECT '{"type":' || to_json(kind)::text || ',"schema":' || to_json(source_schema)::text
        || ',"table":' || to_json(source_name)::text || ',"id":' || id::text || '}';
$$;

-- The parts of an id of the given kind ('node' or 'edge'): its table's SQL Server and PostgreSQL
-- names and its number. No row when the text is not such an id: not a JSON object of exactly the
-- keys type, schema, table and id, an id that is not a whole number, or a table that is not a
-- graph table of that kind. SQL Server reads such a value as NULL.
CREATE OR REPLACE FUNCTION mssql_compat.graph_parse(value text, kind text)
RETURNS TABLE (source_schema text, source_name text, target_schema text, target_name text, id bigint)
LANGUAGE plpgsql STABLE AS $$
DECLARE
    j jsonb;
BEGIN
    IF value IS NULL THEN
        RETURN;
    END IF;
    BEGIN
        j := value::jsonb;
    EXCEPTION WHEN others THEN
        RETURN;
    END;
    IF jsonb_typeof(j) <> 'object'
       OR (SELECT count(*) FROM jsonb_object_keys(j)) <> 4
       OR jsonb_typeof(j -> 'type') IS DISTINCT FROM 'string' OR j ->> 'type' <> kind
       OR jsonb_typeof(j -> 'schema') IS DISTINCT FROM 'string'
       OR jsonb_typeof(j -> 'table') IS DISTINCT FROM 'string'
       OR jsonb_typeof(j -> 'id') IS DISTINCT FROM 'number'
       OR (j ->> 'id') !~ '^-?[0-9]+$' THEN
        RETURN;
    END IF;
    RETURN QUERY
    SELECT g.source_schema, g.source_name, g.target_schema, g.target_name, (j ->> 'id')::bigint
    FROM mssql_compat.graph_tables AS g
    WHERE lower(g.source_schema) = lower(j ->> 'schema') AND lower(g.source_name) = lower(j ->> 'table')
      AND g.is_edge = (kind = 'edge');
END $$;

-- A node id as SQL Server writes it, or NULL when the text is not one ($from_id, $to_id).
CREATE OR REPLACE FUNCTION mssql_compat.graph_node_id(value text)
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT mssql_compat.graph_format('node', p.source_schema, p.source_name, p.id) FROM mssql_compat.graph_parse(value, 'node') AS p;
$$;

-- OBJECT_ID_FROM_NODE_ID and OBJECT_ID_FROM_EDGE_ID: the table's id (its PostgreSQL oid, as
-- the other catalog functions give it), or NULL.
CREATE OR REPLACE FUNCTION mssql_compat.graph_object_id(value text, kind text)
RETURNS integer LANGUAGE sql STABLE AS $$
    SELECT CAST(CAST(to_regclass(format('%I.%I', p.target_schema, p.target_name)) AS oid) AS integer)
    FROM mssql_compat.graph_parse(value, kind) AS p;
$$;

-- GRAPH_ID_FROM_NODE_ID and GRAPH_ID_FROM_EDGE_ID: the id's number, or NULL.
CREATE OR REPLACE FUNCTION mssql_compat.graph_number(value text, kind text)
RETURNS bigint LANGUAGE sql STABLE AS $$
    SELECT p.id FROM mssql_compat.graph_parse(value, kind) AS p;
$$;

-- NODE_ID_FROM_PARTS and EDGE_ID_FROM_PARTS: the id of that number in the table of that id, or
-- NULL when it is not a graph table of the kind.
CREATE OR REPLACE FUNCTION mssql_compat.graph_id_from_parts(kind text, object_id integer, id bigint)
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT mssql_compat.graph_format(kind, g.source_schema, g.source_name, id)
    FROM mssql_compat.graph_tables AS g
    WHERE g.is_edge = (kind = 'edge') AND id IS NOT NULL
      AND CAST(CAST(to_regclass(format('%I.%I', g.target_schema, g.target_name)) AS oid) AS integer) = object_id;
$$;

-- BEFORE INSERT OR UPDATE on each node and edge table. Arguments: 'node' or 'edge', the table's
-- SQL Server schema and name, and the sequence its numbers come from (from 0, as SQL Server's).
-- A row without an id gets the next; one with an id must name this table (else SQL Server's
-- 13921), and the numbers continue after the highest. An edge's $from_id and $to_id are written
-- in SQL Server's form, NULL when they are not node ids (the column is NOT NULL, as SQL Server
-- refuses such an edge). None of the three can be changed by an UPDATE (SQL Server's 271).
CREATE OR REPLACE FUNCTION mssql_compat.graph_row() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    kind text := TG_ARGV[0];
    column_name text := '$' || TG_ARGV[0] || '_id';
    given text;
    parsed record;
    last_number bigint;
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF kind = 'node' THEN
            IF NEW."$node_id" IS DISTINCT FROM OLD."$node_id" THEN
                RAISE EXCEPTION 'The column "$node_id" cannot be modified because it is either a computed column or is the result of a UNION operator.';
            END IF;
        ELSIF NEW."$edge_id" IS DISTINCT FROM OLD."$edge_id" OR NEW."$from_id" IS DISTINCT FROM OLD."$from_id" OR NEW."$to_id" IS DISTINCT FROM OLD."$to_id" THEN
            RAISE EXCEPTION 'The column "%" cannot be modified because it is either a computed column or is the result of a UNION operator.',
                CASE WHEN NEW."$edge_id" IS DISTINCT FROM OLD."$edge_id" THEN '$edge_id' WHEN NEW."$from_id" IS DISTINCT FROM OLD."$from_id" THEN '$from_id' ELSE '$to_id' END;
        END IF;
        RETURN NEW;
    END IF;

    -- A record field is read only in the branch for its kind: a node row has no $edge_id.
    IF kind = 'node' THEN
        given := NEW."$node_id";
    ELSE
        given := NEW."$edge_id";
    END IF;
    IF given IS NULL THEN
        given := mssql_compat.graph_format(kind, TG_ARGV[1], TG_ARGV[2], nextval(CAST(TG_ARGV[3] AS regclass)));
    ELSE
        SELECT * INTO parsed FROM mssql_compat.graph_parse(given, kind) AS p
        WHERE p.target_schema = TG_TABLE_SCHEMA AND p.target_name = TG_TABLE_NAME;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'JSON data for INSERT/UPDATE of graph pseudocolumn ''%'' is malformed.', column_name;
        END IF;
        given := mssql_compat.graph_format(kind, parsed.source_schema, parsed.source_name, parsed.id);
        EXECUTE format('SELECT CASE WHEN is_called THEN last_value ELSE last_value - 1 END FROM %s', TG_ARGV[3]) INTO last_number;
        IF parsed.id > last_number THEN
            PERFORM setval(CAST(TG_ARGV[3] AS regclass), parsed.id);
        END IF;
    END IF;
    IF kind = 'node' THEN
        NEW."$node_id" := given;
    ELSE
        NEW."$edge_id" := given;
        NEW."$from_id" := mssql_compat.graph_node_id(NEW."$from_id");
        NEW."$to_id" := mssql_compat.graph_node_id(NEW."$to_id");
    END IF;
    RETURN NEW;
END $$;

-- AFTER INSERT on an edge table with an edge constraint. Arguments: the constraint's name, the
-- edge table's SQL Server name, then for each connection the PostgreSQL names (schema, table) of
-- its FROM and TO node tables. The edge must join two nodes that exist, of a connection's tables
-- (else SQL Server's 547).
CREATE OR REPLACE FUNCTION mssql_compat.graph_edge_check() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    from_node record;
    to_node record;
    i integer := 2;
    found_one boolean := false;
BEGIN
    SELECT * INTO from_node FROM mssql_compat.graph_parse(NEW."$from_id", 'node');
    SELECT * INTO to_node FROM mssql_compat.graph_parse(NEW."$to_id", 'node');
    IF from_node.target_name IS NOT NULL AND to_node.target_name IS NOT NULL THEN
        WHILE i + 3 < TG_NARGS AND NOT found_one LOOP
            IF from_node.target_schema = TG_ARGV[i] AND from_node.target_name = TG_ARGV[i + 1]
               AND to_node.target_schema = TG_ARGV[i + 2] AND to_node.target_name = TG_ARGV[i + 3] THEN
                found_one := true;
            END IF;
            i := i + 4;
        END LOOP;
    END IF;
    IF found_one THEN
        EXECUTE format('SELECT EXISTS (SELECT 1 FROM %I.%I WHERE "$node_id" = $1) AND EXISTS (SELECT 1 FROM %I.%I WHERE "$node_id" = $2)',
            from_node.target_schema, from_node.target_name, to_node.target_schema, to_node.target_name)
            INTO found_one USING NEW."$from_id", NEW."$to_id";
    END IF;
    IF NOT found_one THEN
        RAISE EXCEPTION USING ERRCODE = '23503',
            MESSAGE = format('The %s statement conflicted with the EDGE constraint "%s". The conflict occurred in database "%s", table "%s".',
                TG_OP, TG_ARGV[0], current_database(), TG_ARGV[1]);
    END IF;
    RETURN NULL;
END $$;

-- BEFORE DELETE on a node table an edge constraint names. Arguments: the constraint's name, the
-- edge table's PostgreSQL schema and name, its SQL Server name, and CASCADE or NO ACTION. CASCADE
-- deletes the node's edges; NO ACTION refuses while it has any (SQL Server's 547).
CREATE OR REPLACE FUNCTION mssql_compat.graph_node_delete() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    referenced boolean;
BEGIN
    IF TG_ARGV[4] = 'CASCADE' THEN
        EXECUTE format('DELETE FROM %I.%I WHERE "$from_id" = $1 OR "$to_id" = $1', TG_ARGV[1], TG_ARGV[2]) USING OLD."$node_id";
    ELSE
        EXECUTE format('SELECT EXISTS (SELECT 1 FROM %I.%I WHERE "$from_id" = $1 OR "$to_id" = $1)', TG_ARGV[1], TG_ARGV[2])
            INTO referenced USING OLD."$node_id";
        IF referenced THEN
            RAISE EXCEPTION USING ERRCODE = '23503',
                MESSAGE = format('The DELETE statement conflicted with the EDGE REFERENCE constraint "%s". The conflict occurred in database "%s", table "%s".',
                    TG_ARGV[0], current_database(), TG_ARGV[3]);
        END IF;
    END IF;
    RETURN OLD;
END $$;

-- sql2pg: phase Tables

-- sql2pg:object Table public.city status=Converted
CREATE SEQUENCE public.city_graph_id_seq AS bigint START WITH 0 INCREMENT BY 1 MINVALUE 0 NO MAXVALUE NO CYCLE;
CREATE TABLE public.city (
    "$node_id" text NOT NULL,
    id integer NOT NULL,
    name varchar(20)
);
SELECT mssql_compat.graph_register('node', 'dbo', 'City', 'public', 'city');
CREATE TRIGGER city_graph BEFORE INSERT OR UPDATE ON public.city
FOR EACH ROW
EXECUTE FUNCTION mssql_compat.graph_row('node', 'dbo', 'City', 'public.city_graph_id_seq');

-- sql2pg:object Table public.friend status=Converted
CREATE SEQUENCE public.friend_graph_id_seq AS bigint START WITH 0 INCREMENT BY 1 MINVALUE 0 NO MAXVALUE NO CYCLE;
CREATE TABLE public.friend (
    "$edge_id" text NOT NULL,
    "$from_id" text NOT NULL,
    "$to_id" text NOT NULL,
    weight integer
);
SELECT mssql_compat.graph_register('edge', 'dbo', 'Friend', 'public', 'friend');
CREATE TRIGGER friend_graph BEFORE INSERT OR UPDATE ON public.friend
FOR EACH ROW
EXECUTE FUNCTION mssql_compat.graph_row('edge', 'dbo', 'Friend', 'public.friend_graph_id_seq');

-- sql2pg:object Table public.livesin status=Converted
CREATE SEQUENCE public.livesin_graph_id_seq AS bigint START WITH 0 INCREMENT BY 1 MINVALUE 0 NO MAXVALUE NO CYCLE;
CREATE TABLE public.livesin (
    "$edge_id" text NOT NULL,
    "$from_id" text NOT NULL,
    "$to_id" text NOT NULL
);
SELECT mssql_compat.graph_register('edge', 'dbo', 'LivesIn', 'public', 'livesin');
CREATE TRIGGER livesin_graph BEFORE INSERT OR UPDATE ON public.livesin
FOR EACH ROW
EXECUTE FUNCTION mssql_compat.graph_row('edge', 'dbo', 'LivesIn', 'public.livesin_graph_id_seq');

-- sql2pg:object Table public.person status=Converted
CREATE SEQUENCE public.person_graph_id_seq AS bigint START WITH 0 INCREMENT BY 1 MINVALUE 0 NO MAXVALUE NO CYCLE;
CREATE TABLE public.person (
    "$node_id" text NOT NULL,
    id integer NOT NULL,
    name varchar(20),
    born date,
    balance numeric(10,2),
    code char(4)
);
SELECT mssql_compat.graph_register('node', 'dbo', 'Person', 'public', 'person');
CREATE TRIGGER person_graph BEFORE INSERT OR UPDATE ON public.person
FOR EACH ROW
EXECUTE FUNCTION mssql_compat.graph_row('node', 'dbo', 'Person', 'public.person_graph_id_seq');

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object Procedure public.everything status=Manual
CREATE FUNCTION public.everything()
RETURNS TABLE ("$node_id" varchar(1000), id integer, name varchar(20), born date, balance numeric(10,2), code char(4), "$edge_id" varchar(1000), "$from_id" varchar(1000), "$to_id" varchar(1000), weight integer, "$node_id_2" varchar(1000), id_2 integer, name_2 varchar(20), born_2 date, balance_2 numeric(10,2), code_2 char(4))
LANGUAGE plpgsql
STABLE
AS $$
#variable_conflict use_column
BEGIN
    /* sql2pg:untranslated S2P3052
    SELECT * FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2 WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+));
    */
END;
$$;

-- sql2pg:object View public.meet status=Converted
CREATE VIEW public.meet AS
SELECT a.name AS a, b.name AS b, (SELECT count(u.v) FROM unnest(p2_path.path_v1) AS u (v)) AS stepsa, (SELECT count(u.v) FROM unnest(p3_path.path_v1) AS u (v)) AS stepsb
FROM public.person AS a, public.person AS b, LATERAL (WITH RECURSIVE graph_walk AS (SELECT path_step.path_end, path_step.path_depth, array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p2."$node_id" AS path_end, 1 AS path_depth, ARRAY[CAST(p2.name AS varchar)] AS path_v1, row_number() OVER (PARTITION BY p2."$node_id") AS path_rank FROM public.friend AS f, public.person AS p2 WHERE f."$to_id" = a."$node_id" AND f."$from_id" = p2."$node_id") AS path_step WHERE path_step.path_rank = 1 UNION ALL SELECT path_step.path_end, path_step.path_depth, path_step.path_visited || array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p2."$node_id" AS path_end, graph_walk.path_depth + 1 AS path_depth, graph_walk.path_visited, graph_walk.path_v1 || CAST(p2.name AS varchar) AS path_v1, row_number() OVER (PARTITION BY p2."$node_id") AS path_rank FROM graph_walk, public.friend AS f, public.person AS p2 WHERE f."$to_id" = graph_walk.path_end AND f."$from_id" = p2."$node_id" AND p2."$node_id" <> ALL (graph_walk.path_visited)) AS path_step WHERE path_step.path_rank = 1) SELECT path_end, path_depth, path_v1 FROM graph_walk) AS p2_path, LATERAL (WITH RECURSIVE graph_walk AS (SELECT path_step.path_end, path_step.path_depth, array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p3."$node_id" AS path_end, 1 AS path_depth, ARRAY[CAST(p3.name AS varchar)] AS path_v1, row_number() OVER (PARTITION BY p3."$node_id") AS path_rank FROM public.friend AS f2, public.person AS p3 WHERE f2."$to_id" = b."$node_id" AND f2."$from_id" = p3."$node_id") AS path_step WHERE path_step.path_rank = 1 UNION ALL SELECT path_step.path_end, path_step.path_depth, path_step.path_visited || array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p3."$node_id" AS path_end, graph_walk.path_depth + 1 AS path_depth, graph_walk.path_visited, graph_walk.path_v1 || CAST(p3.name AS varchar) AS path_v1, row_number() OVER (PARTITION BY p3."$node_id") AS path_rank FROM graph_walk, public.friend AS f2, public.person AS p3 WHERE f2."$to_id" = graph_walk.path_end AND f2."$from_id" = p3."$node_id" AND p3."$node_id" <> ALL (graph_walk.path_visited) AND graph_walk.path_depth < 3) AS path_step WHERE path_step.path_rank = 1) SELECT path_end, path_depth, path_v1 FROM graph_walk) AS p3_path
WHERE p2_path.path_end = p3_path.path_end;

-- sql2pg:object View public.neighbourhood status=Converted
CREATE VIEW public.neighbourhood AS
SELECT p1.name, c2.name AS city, (SELECT string_agg(u.v, ',' ORDER BY u.i) FROM unnest(p3_path.path_v1) WITH ORDINALITY AS u (v, i)) AS cities
FROM public.person AS p1, public.livesin AS home, public.city AS c2, LATERAL (WITH RECURSIVE graph_walk AS (SELECT path_step.path_end, path_step.path_depth, array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p3."$node_id" AS path_end, 1 AS path_depth, ARRAY[CAST(c.name AS text)] AS path_v1, row_number() OVER (PARTITION BY p3."$node_id") AS path_rank FROM public.friend AS f, public.person AS p2, public.livesin AS l, public.city AS c, public.livesin AS l2, public.person AS p3 WHERE f."$from_id" = p1."$node_id" AND f."$to_id" = p2."$node_id" AND l."$from_id" = p2."$node_id" AND l."$to_id" = c."$node_id" AND l2."$to_id" = c."$node_id" AND l2."$from_id" = p3."$node_id") AS path_step WHERE path_step.path_rank = 1 UNION ALL SELECT path_step.path_end, path_step.path_depth, path_step.path_visited || array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1 FROM (SELECT p3."$node_id" AS path_end, graph_walk.path_depth + 1 AS path_depth, graph_walk.path_visited, graph_walk.path_v1 || CAST(c.name AS text) AS path_v1, row_number() OVER (PARTITION BY p3."$node_id") AS path_rank FROM graph_walk, public.friend AS f, public.person AS p2, public.livesin AS l, public.city AS c, public.livesin AS l2, public.person AS p3 WHERE f."$from_id" = graph_walk.path_end AND f."$to_id" = p2."$node_id" AND l."$from_id" = p2."$node_id" AND l."$to_id" = c."$node_id" AND l2."$to_id" = c."$node_id" AND l2."$from_id" = p3."$node_id" AND p3."$node_id" <> ALL (graph_walk.path_visited)) AS path_step WHERE path_step.path_rank = 1) SELECT path_end, path_depth, path_v1 FROM graph_walk) AS p3_path, LATERAL (WITH RECURSIVE graph_walk AS (SELECT path_step.path_end, path_step.path_depth, array_agg(path_step.path_end) OVER () AS path_visited FROM (SELECT p4."$node_id" AS path_end, 1 AS path_depth, row_number() OVER (PARTITION BY p4."$node_id") AS path_rank FROM public.friend AS f3, public.person AS p4 WHERE f3."$from_id" = p3_path.path_end AND f3."$to_id" = p4."$node_id") AS path_step WHERE path_step.path_rank = 1 UNION ALL SELECT path_step.path_end, path_step.path_depth, path_step.path_visited || array_agg(path_step.path_end) OVER () AS path_visited FROM (SELECT p4."$node_id" AS path_end, graph_walk.path_depth + 1 AS path_depth, graph_walk.path_visited, row_number() OVER (PARTITION BY p4."$node_id") AS path_rank FROM graph_walk, public.friend AS f3, public.person AS p4 WHERE f3."$from_id" = graph_walk.path_end AND f3."$to_id" = p4."$node_id" AND p4."$node_id" <> ALL (graph_walk.path_visited) AND graph_walk.path_depth < 2) AS path_step WHERE path_step.path_rank = 1) SELECT path_end, path_depth FROM graph_walk) AS p4_path
WHERE home."$from_id" = p4_path.path_end AND home."$to_id" = c2."$node_id";

-- sql2pg:object View public.reach status=Converted
CREATE VIEW public.reach AS
SELECT p1.name, (SELECT string_agg(u.v, '->' ORDER BY u.i) FROM unnest(p2_path.path_v1) WITH ORDINALITY AS u (v, i)) AS path, p2_path.path_v2[p2_path.path_depth] AS born, (SELECT CAST(trunc(avg(u.v), 6) AS numeric(38,6)) FROM unnest(p2_path.path_v3) AS u (v)) AS balance, (SELECT max(u.v) FROM unnest(p2_path.path_v4) AS u (v)) AS code, (SELECT sum(u.v) FROM unnest(p2_path.path_v5) AS u (v)) AS total
FROM public.person AS p1, LATERAL (WITH RECURSIVE graph_walk AS (SELECT path_step.path_end, path_step.path_depth, array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1, path_step.path_v2, path_step.path_v3, path_step.path_v4, path_step.path_v5 FROM (SELECT p2."$node_id" AS path_end, 1 AS path_depth, ARRAY[CAST(p2.name AS text)] AS path_v1, ARRAY[CAST(p2.born AS date)] AS path_v2, ARRAY[CAST(p2.balance AS numeric)] AS path_v3, ARRAY[CAST(p2.code AS bpchar)] AS path_v4, ARRAY[CAST(f.weight AS integer)] AS path_v5, row_number() OVER (PARTITION BY p2."$node_id") AS path_rank FROM public.friend AS f, public.person AS p2 WHERE f."$from_id" = p1."$node_id" AND f."$to_id" = p2."$node_id") AS path_step WHERE path_step.path_rank = 1 UNION ALL SELECT path_step.path_end, path_step.path_depth, path_step.path_visited || array_agg(path_step.path_end) OVER () AS path_visited, path_step.path_v1, path_step.path_v2, path_step.path_v3, path_step.path_v4, path_step.path_v5 FROM (SELECT p2."$node_id" AS path_end, graph_walk.path_depth + 1 AS path_depth, graph_walk.path_visited, graph_walk.path_v1 || CAST(p2.name AS text) AS path_v1, graph_walk.path_v2 || CAST(p2.born AS date) AS path_v2, graph_walk.path_v3 || CAST(p2.balance AS numeric) AS path_v3, graph_walk.path_v4 || CAST(p2.code AS bpchar) AS path_v4, graph_walk.path_v5 || CAST(f.weight AS integer) AS path_v5, row_number() OVER (PARTITION BY p2."$node_id") AS path_rank FROM graph_walk, public.friend AS f, public.person AS p2 WHERE f."$from_id" = graph_walk.path_end AND f."$to_id" = p2."$node_id" AND p2."$node_id" <> ALL (graph_walk.path_visited)) AS path_step WHERE path_step.path_rank = 1) SELECT path_end, path_depth, path_v1, path_v2, path_v3, path_v4, path_v5 FROM graph_walk) AS p2_path
WHERE p1.name = 'Ann';

-- sql2pg:object Procedure public.unfriend status=Manual
CREATE PROCEDURE public.unfriend()
LANGUAGE plpgsql
AS $$
#variable_conflict use_column
BEGIN
    /* sql2pg:untranslated S2P3052
    UPDATE p1 SET Name = p1.Name FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2 WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+));
    */
END;
$$;

-- sql2pg: phase Indexes

-- sql2pg:object Index public.graph_unique_index_city status=Converted
CREATE UNIQUE INDEX graph_unique_index_city ON public.city ("$node_id");

-- sql2pg:object Index public.graph_unique_index_friend status=Converted
CREATE UNIQUE INDEX graph_unique_index_friend ON public.friend ("$edge_id");

-- sql2pg:object Index public.graph_unique_index_livesin status=Converted
CREATE UNIQUE INDEX graph_unique_index_livesin ON public.livesin ("$edge_id");

-- sql2pg:object Index public.graph_unique_index_person status=Converted
CREATE UNIQUE INDEX graph_unique_index_person ON public.person ("$node_id");

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.city.city_pkey status=Converted
ALTER TABLE public.city ADD CONSTRAINT city_pkey PRIMARY KEY (id);

-- sql2pg:object Constraint public.person.person_pkey status=Converted
ALTER TABLE public.person ADD CONSTRAINT person_pkey PRIMARY KEY (id);
