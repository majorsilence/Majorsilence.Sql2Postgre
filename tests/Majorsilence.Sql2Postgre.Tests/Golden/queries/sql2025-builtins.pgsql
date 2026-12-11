SELECT unistr(CAST('caf\00E9 \+01F600' AS text)) AS u, unistr('x\0041$') AS custom, translate(encode(CAST('\xfbff' AS bytea), 'base64'), E'\n', '') AS b64, rtrim(translate(encode(CAST('\xfbff' AS bytea), 'base64'), E'+/\n', '-_'), '=') AS url, mssql_compat.base64_decode(CAST('-_8' AS text)) AS raw;

SELECT mssql_compat.product(CAST(x AS integer)) AS p, mssql_compat.product(DISTINCT CAST(x AS integer)) AS pd, CAST(mssql_compat.product(CAST(CAST(x AS numeric(5,2)) AS numeric)) AS numeric(38,6)) AS pdec, mssql_compat.product(CAST(CAST(x AS double precision) AS double precision)) AS pf
FROM (VALUES (2), (3), (3)) AS t (x);

SELECT x, mssql_compat.product(CAST(x AS integer)) OVER (ORDER BY x NULLS FIRST ROWS UNBOUNDED PRECEDING) AS running
FROM (VALUES (1), (2), (3)) AS t (x);

SELECT regexp_count(CAST('a1b22' AS text), '[0-9]', 1, '') AS n, regexp_substr(CAST('a1b22c333' AS text), '[0-9]+', 1, 2, '', 0) AS second, regexp_instr(CAST('a1b22c333' AS text), '[0-9]+', 1, 2, 1, '', 0) AS after_second, regexp_replace(CAST('a.b c' AS text), '\yc|\.', CAST('_' AS text), 1, 0, '') AS replaced, regexp_replace(CAST('a1b2' AS text), '([0-9])', CAST('<\1>' AS text), 1, 2, 'i') AS second_only, regexp_substr(CAST('x' || chr(10) || 'y' AS text), 'x.y', 1, 1, '', 0) AS dotall
WHERE regexp_like(CAST('Hello' AS text), '^h[^\n]*o$', 'i') AND NOT regexp_like(CAST('ab' AS text), '[[:digit:]]', 'w');
