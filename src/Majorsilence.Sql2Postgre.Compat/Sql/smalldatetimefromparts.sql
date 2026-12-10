-- SMALLDATETIMEFROMPARTS(year, month, day, hour, minute).
CREATE OR REPLACE FUNCTION {schema}.smalldatetimefromparts(y integer, mo integer, d integer, h integer, mi integer) RETURNS timestamp
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT make_timestamp(y, mo, d, h, mi, 0)
$$;
