-- DATETIMEOFFSETFROMPARTS(year, month, day, hour, minute, seconds, fractions, hour_offset,
-- minute_offset, precision): the instant, which is all timestamptz keeps; fractions counts units of
-- 10^-precision seconds, and the minute offset has the hour offset's sign.
CREATE OR REPLACE FUNCTION {schema}.datetimeoffsetfromparts(y integer, mo integer, d integer, h integer, mi integer, s integer, fractions integer, hour_offset integer, minute_offset integer, digits integer) RETURNS timestamptz
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT (make_timestamp(y, mo, d, h, mi, (s + fractions::numeric / power(10::numeric, digits))::double precision)
        - make_interval(hours => hour_offset, mins => minute_offset)) AT TIME ZONE 'UTC'
$$;
