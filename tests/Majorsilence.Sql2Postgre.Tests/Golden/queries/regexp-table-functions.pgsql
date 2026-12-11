SELECT value, ordinal
FROM regexp_split_to_table(CAST('a,b,,c' AS text), ',', '') WITH ORDINALITY AS t (value, ordinal);

SELECT *
FROM mssql_compat.regexp_match_rows(CAST('a1b22' AS text), '([a-z])([0-9]+)', '', 2) AS m (match_id, start_position, end_position, match_value, substring_matches);

SELECT c.name, m.match_value
FROM shop.customer AS c CROSS JOIN LATERAL mssql_compat.regexp_match_rows(CAST(c.email AS text), '[a-z]+', 'i', 0) AS m (match_id, start_position, end_position, match_value, substring_matches);
