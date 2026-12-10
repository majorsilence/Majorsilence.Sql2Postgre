-- DATALENGTH(s) for an nvarchar value, as SQL Server counts it: two bytes per UTF-16 code unit
-- (four for a character outside the Basic Multilingual Plane). octet_length would count UTF-8.
CREATE OR REPLACE FUNCTION {schema}.datalength_nvarchar(s text) RETURNS integer
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT 2 * (2 * length(s) - length(regexp_replace(s, '[\U00010000-\U0010FFFF]', '', 'g')))
$$;
