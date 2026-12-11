-- BASE64_DECODE(text) (SQL Server 2025): the bytes a base64 string encodes. SQL Server accepts the
-- URL-safe alphabet (- and _) and a string without its = padding; PostgreSQL's decode(…, 'base64')
-- takes neither, so both are put back first.
CREATE OR REPLACE FUNCTION {schema}.base64_decode(value text) RETURNS bytea
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
SELECT decode(rpad(t, (length(t) + 3) / 4 * 4, '='), 'base64')
FROM (SELECT translate(value, '-_', '+/') AS t) AS s
$$;
