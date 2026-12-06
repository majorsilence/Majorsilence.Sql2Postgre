-- DATETIME2FROMPARTS(year, month, day, hour, minute, seconds, fractions, precision): fractions
-- counts units of 10^-precision seconds.
CREATE OR REPLACE FUNCTION {schema}.datetime2fromparts(y integer, mo integer, d integer, h integer, mi integer, s integer, fractions integer, digits integer) RETURNS timestamp
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT make_timestamp(y, mo, d, h, mi, (s + fractions::numeric / power(10::numeric, digits))::double precision)
$$;
