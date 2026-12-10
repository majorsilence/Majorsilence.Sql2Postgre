-- TIMEFROMPARTS(hour, minute, seconds, fractions, precision): fractions counts units of
-- 10^-precision seconds.
CREATE OR REPLACE FUNCTION {schema}.timefromparts(h integer, mi integer, s integer, fractions integer, digits integer) RETURNS time
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT make_time(h, mi, (s + fractions::numeric / power(10::numeric, digits))::double precision)
$$;
