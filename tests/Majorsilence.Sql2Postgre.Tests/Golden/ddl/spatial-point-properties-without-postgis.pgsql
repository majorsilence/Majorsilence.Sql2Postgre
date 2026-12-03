-- sql2pg: phase Schemas

-- sql2pg:object Schema mssql_compat status=Converted
CREATE SCHEMA IF NOT EXISTS mssql_compat;

-- sql2pg: phase Compat

-- sql2pg:object Function mssql_compat.wkb_point status=Converted
-- A point's coordinate read from the well-known binary SQL Server's STAsBinary() writes, which is
-- what a geography or geometry column holds without PostGIS: axis 0 is x (a geography's
-- longitude), axis 1 is y (its latitude). Anything but a point (an empty point is written as an
-- empty MULTIPOINT) gives NULL, as Lat, Long, STX and STY do in SQL Server. The eight bytes are an
-- IEEE 754 double, decoded exactly (core PostgreSQL has no cast from bytea to float8).
CREATE OR REPLACE FUNCTION mssql_compat.wkb_point_coord(wkb bytea, axis int) RETURNS float8
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    little boolean;
    hex text;
    bits bigint;
    exponent int;
    mantissa bigint;
    value float8;
BEGIN
    IF octet_length(wkb) < 21 OR get_byte(wkb, 0) NOT IN (0, 1) THEN
        RETURN NULL;
    END IF;
    little := get_byte(wkb, 0) = 1;
    hex := encode(substring(wkb from 2 for 4), 'hex');
    IF hex <> (CASE WHEN little THEN '01000000' ELSE '00000001' END) THEN
        RETURN NULL;
    END IF;
    hex := encode(substring(wkb from 6 + 8 * axis for 8), 'hex');
    IF little THEN
        hex := (SELECT string_agg(substr(hex, 15 - 2 * i, 2), '' ORDER BY i) FROM generate_series(0, 7) AS i);
    END IF;
    bits := ('x' || hex)::bit(64)::bigint;
    exponent := ((bits >> 52) & 2047)::int;
    mantissa := bits & 4503599627370495;    -- the low 52 bits
    IF exponent = 2047 THEN                  -- NaN or infinity
        RETURN NULL;
    ELSIF exponent = 0 THEN                  -- zero or subnormal
        value := mantissa::float8 * power(2::float8, -1074);
    ELSE
        value := (mantissa + 4503599627370496)::float8 * power(2::float8, exponent - 1075);
    END IF;
    RETURN CASE WHEN bits < 0 THEN -value ELSE value END;
END
$$;

-- sql2pg: phase Tables

-- sql2pg:object Table public.city status=ConvertedWithWarnings
CREATE TABLE public.city (
    cityid integer NOT NULL,
    location bytea,
    shape bytea
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object View public.cityheights status=Manual
/* sql2pg:untranslated S2P3030
CREATE VIEW dbo.CityHeights AS
SELECT CityId, Location.Z AS Height FROM dbo.City;
*/

-- sql2pg:object View public.citypoints status=Converted
CREATE VIEW public.citypoints AS
SELECT cityid, mssql_compat.wkb_point_coord(location, 1) AS latitude, mssql_compat.wkb_point_coord(location, 0) AS longitude, mssql_compat.wkb_point_coord(shape, 0) AS x, mssql_compat.wkb_point_coord(shape, 1) AS y
FROM public.city;

-- sql2pg:object Procedure public.nearby status=Converted
CREATE FUNCTION public.nearby(lat double precision)
RETURNS TABLE (cityid integer)
LANGUAGE plpgsql
STABLE
AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY SELECT CAST(c.cityid AS integer) AS cityid
        FROM public.city AS c
        WHERE abs(mssql_compat.wkb_point_coord(c.location, 1) - nearby.lat) < 1;
END;
$$;

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.city.city_pkey status=Converted
ALTER TABLE public.city ADD CONSTRAINT city_pkey PRIMARY KEY (cityid);
