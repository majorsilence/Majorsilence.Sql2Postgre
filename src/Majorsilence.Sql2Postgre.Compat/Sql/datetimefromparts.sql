-- DATETIMEFROMPARTS(year, month, day, hour, minute, seconds, milliseconds), as a function for callers
-- that need one (an EF Core DbFunction); T-SQL's own call is translated inline.
CREATE OR REPLACE FUNCTION {schema}.datetimefromparts(y integer, mo integer, d integer, h integer, mi integer, s integer, ms integer) RETURNS timestamp
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT make_timestamp(y, mo, d, h, mi, (s + ms::numeric / 1000)::double precision)
$$;
