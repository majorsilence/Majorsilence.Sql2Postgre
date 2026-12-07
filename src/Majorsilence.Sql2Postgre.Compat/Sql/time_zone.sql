-- Windows time zone names, as SQL Server's AT TIME ZONE takes them (sys.time_zone_info), as the
-- IANA names PostgreSQL knows; the names match case-insensitively, and an unknown one raises SQL
-- Server's error. at_time_zone(x, zone): a timestamp is a local time in the zone; a timestamptz is
-- the same instant. offset_interval: an offset written '+05:30' or in minutes.
CREATE OR REPLACE FUNCTION {schema}.time_zone(name text) RETURNS text
LANGUAGE plpgsql IMMUTABLE PARALLEL SAFE AS $$
DECLARE
    zone text;
BEGIN
    IF name IS NULL THEN
        RETURN NULL;
    END IF;
    zone := CASE lower(name)
        WHEN 'afghanistan standard time' THEN 'Asia/Kabul'
        WHEN 'alaskan standard time' THEN 'America/Anchorage'
        WHEN 'aleutian standard time' THEN 'America/Adak'
        WHEN 'altai standard time' THEN 'Asia/Barnaul'
        WHEN 'arab standard time' THEN 'Asia/Riyadh'
        WHEN 'arabian standard time' THEN 'Asia/Dubai'
        WHEN 'arabic standard time' THEN 'Asia/Baghdad'
        WHEN 'argentina standard time' THEN 'America/Argentina/Buenos_Aires'
        WHEN 'astrakhan standard time' THEN 'Europe/Astrakhan'
        WHEN 'atlantic standard time' THEN 'America/Halifax'
        WHEN 'aus central standard time' THEN 'Australia/Darwin'
        WHEN 'aus central w. standard time' THEN 'Australia/Eucla'
        WHEN 'aus eastern standard time' THEN 'Australia/Sydney'
        WHEN 'azerbaijan standard time' THEN 'Asia/Baku'
        WHEN 'azores standard time' THEN 'Atlantic/Azores'
        WHEN 'bahia standard time' THEN 'America/Bahia'
        WHEN 'bangladesh standard time' THEN 'Asia/Dhaka'
        WHEN 'belarus standard time' THEN 'Europe/Minsk'
        WHEN 'bougainville standard time' THEN 'Pacific/Bougainville'
        WHEN 'canada central standard time' THEN 'America/Regina'
        WHEN 'cape verde standard time' THEN 'Atlantic/Cape_Verde'
        WHEN 'caucasus standard time' THEN 'Asia/Yerevan'
        WHEN 'cen. australia standard time' THEN 'Australia/Adelaide'
        WHEN 'central america standard time' THEN 'America/Guatemala'
        WHEN 'central asia standard time' THEN 'Asia/Bishkek'
        WHEN 'central brazilian standard time' THEN 'America/Cuiaba'
        WHEN 'central europe standard time' THEN 'Europe/Budapest'
        WHEN 'central european standard time' THEN 'Europe/Warsaw'
        WHEN 'central pacific standard time' THEN 'Pacific/Guadalcanal'
        WHEN 'central standard time' THEN 'America/Chicago'
        WHEN 'central standard time (mexico)' THEN 'America/Mexico_City'
        WHEN 'chatham islands standard time' THEN 'Pacific/Chatham'
        WHEN 'china standard time' THEN 'Asia/Shanghai'
        WHEN 'cuba standard time' THEN 'America/Havana'
        WHEN 'dateline standard time' THEN 'Etc/GMT+12'
        WHEN 'e. africa standard time' THEN 'Africa/Nairobi'
        WHEN 'e. australia standard time' THEN 'Australia/Brisbane'
        WHEN 'e. europe standard time' THEN 'Europe/Chisinau'
        WHEN 'e. south america standard time' THEN 'America/Sao_Paulo'
        WHEN 'easter island standard time' THEN 'Pacific/Easter'
        WHEN 'eastern standard time' THEN 'America/New_York'
        WHEN 'eastern standard time (mexico)' THEN 'America/Cancun'
        WHEN 'egypt standard time' THEN 'Africa/Cairo'
        WHEN 'ekaterinburg standard time' THEN 'Asia/Yekaterinburg'
        WHEN 'fiji standard time' THEN 'Pacific/Fiji'
        WHEN 'fle standard time' THEN 'Europe/Kyiv'
        WHEN 'georgian standard time' THEN 'Asia/Tbilisi'
        WHEN 'gmt standard time' THEN 'Europe/London'
        WHEN 'greenland standard time' THEN 'America/Nuuk'
        WHEN 'greenwich standard time' THEN 'Atlantic/Reykjavik'
        WHEN 'gtb standard time' THEN 'Europe/Bucharest'
        WHEN 'haiti standard time' THEN 'America/Port-au-Prince'
        WHEN 'hawaiian standard time' THEN 'Pacific/Honolulu'
        WHEN 'india standard time' THEN 'Asia/Kolkata'
        WHEN 'iran standard time' THEN 'Asia/Tehran'
        WHEN 'israel standard time' THEN 'Asia/Jerusalem'
        WHEN 'jordan standard time' THEN 'Asia/Amman'
        WHEN 'kaliningrad standard time' THEN 'Europe/Kaliningrad'
        WHEN 'kamchatka standard time' THEN 'Asia/Kamchatka'
        WHEN 'korea standard time' THEN 'Asia/Seoul'
        WHEN 'libya standard time' THEN 'Africa/Tripoli'
        WHEN 'line islands standard time' THEN 'Pacific/Kiritimati'
        WHEN 'lord howe standard time' THEN 'Australia/Lord_Howe'
        WHEN 'magadan standard time' THEN 'Asia/Magadan'
        WHEN 'magallanes standard time' THEN 'America/Punta_Arenas'
        WHEN 'marquesas standard time' THEN 'Pacific/Marquesas'
        WHEN 'mauritius standard time' THEN 'Indian/Mauritius'
        WHEN 'mid-atlantic standard time' THEN 'Etc/GMT+2'
        WHEN 'middle east standard time' THEN 'Asia/Beirut'
        WHEN 'montevideo standard time' THEN 'America/Montevideo'
        WHEN 'morocco standard time' THEN 'Africa/Casablanca'
        WHEN 'mountain standard time' THEN 'America/Denver'
        WHEN 'mountain standard time (mexico)' THEN 'America/Mazatlan'
        WHEN 'myanmar standard time' THEN 'Asia/Yangon'
        WHEN 'n. central asia standard time' THEN 'Asia/Novosibirsk'
        WHEN 'namibia standard time' THEN 'Africa/Windhoek'
        WHEN 'nepal standard time' THEN 'Asia/Kathmandu'
        WHEN 'new zealand standard time' THEN 'Pacific/Auckland'
        WHEN 'newfoundland standard time' THEN 'America/St_Johns'
        WHEN 'norfolk standard time' THEN 'Pacific/Norfolk'
        WHEN 'north asia east standard time' THEN 'Asia/Irkutsk'
        WHEN 'north asia standard time' THEN 'Asia/Krasnoyarsk'
        WHEN 'north korea standard time' THEN 'Asia/Pyongyang'
        WHEN 'omsk standard time' THEN 'Asia/Omsk'
        WHEN 'pacific sa standard time' THEN 'America/Santiago'
        WHEN 'pacific standard time' THEN 'America/Los_Angeles'
        WHEN 'pacific standard time (mexico)' THEN 'America/Tijuana'
        WHEN 'pakistan standard time' THEN 'Asia/Karachi'
        WHEN 'paraguay standard time' THEN 'America/Asuncion'
        WHEN 'qyzylorda standard time' THEN 'Asia/Qyzylorda'
        WHEN 'romance standard time' THEN 'Europe/Paris'
        WHEN 'russia time zone 10' THEN 'Asia/Srednekolymsk'
        WHEN 'russia time zone 11' THEN 'Asia/Kamchatka'
        WHEN 'russia time zone 3' THEN 'Europe/Samara'
        WHEN 'russian standard time' THEN 'Europe/Moscow'
        WHEN 'sa eastern standard time' THEN 'America/Cayenne'
        WHEN 'sa pacific standard time' THEN 'America/Bogota'
        WHEN 'sa western standard time' THEN 'America/La_Paz'
        WHEN 'saint pierre standard time' THEN 'America/Miquelon'
        WHEN 'sakhalin standard time' THEN 'Asia/Sakhalin'
        WHEN 'samoa standard time' THEN 'Pacific/Apia'
        WHEN 'sao tome standard time' THEN 'Africa/Sao_Tome'
        WHEN 'saratov standard time' THEN 'Europe/Saratov'
        WHEN 'se asia standard time' THEN 'Asia/Bangkok'
        WHEN 'singapore standard time' THEN 'Asia/Singapore'
        WHEN 'south africa standard time' THEN 'Africa/Johannesburg'
        WHEN 'south sudan standard time' THEN 'Africa/Juba'
        WHEN 'sri lanka standard time' THEN 'Asia/Colombo'
        WHEN 'sudan standard time' THEN 'Africa/Khartoum'
        WHEN 'syria standard time' THEN 'Asia/Damascus'
        WHEN 'taipei standard time' THEN 'Asia/Taipei'
        WHEN 'tasmania standard time' THEN 'Australia/Hobart'
        WHEN 'tocantins standard time' THEN 'America/Araguaina'
        WHEN 'tokyo standard time' THEN 'Asia/Tokyo'
        WHEN 'tomsk standard time' THEN 'Asia/Tomsk'
        WHEN 'tonga standard time' THEN 'Pacific/Tongatapu'
        WHEN 'transbaikal standard time' THEN 'Asia/Chita'
        WHEN 'turkey standard time' THEN 'Europe/Istanbul'
        WHEN 'turks and caicos standard time' THEN 'America/Grand_Turk'
        WHEN 'ulaanbaatar standard time' THEN 'Asia/Ulaanbaatar'
        WHEN 'us eastern standard time' THEN 'America/Indiana/Indianapolis'
        WHEN 'us mountain standard time' THEN 'America/Phoenix'
        WHEN 'utc' THEN 'Etc/UTC'
        WHEN 'utc+12' THEN 'Etc/GMT-12'
        WHEN 'utc+13' THEN 'Etc/GMT-13'
        WHEN 'utc-02' THEN 'Etc/GMT+2'
        WHEN 'utc-08' THEN 'Etc/GMT+8'
        WHEN 'utc-09' THEN 'Etc/GMT+9'
        WHEN 'utc-11' THEN 'Etc/GMT+11'
        WHEN 'venezuela standard time' THEN 'America/Caracas'
        WHEN 'vladivostok standard time' THEN 'Asia/Vladivostok'
        WHEN 'volgograd standard time' THEN 'Europe/Volgograd'
        WHEN 'w. australia standard time' THEN 'Australia/Perth'
        WHEN 'w. central africa standard time' THEN 'Africa/Lagos'
        WHEN 'w. europe standard time' THEN 'Europe/Berlin'
        WHEN 'w. mongolia standard time' THEN 'Asia/Hovd'
        WHEN 'west asia standard time' THEN 'Asia/Tashkent'
        WHEN 'west bank standard time' THEN 'Asia/Hebron'
        WHEN 'west pacific standard time' THEN 'Pacific/Port_Moresby'
        WHEN 'yakutsk standard time' THEN 'Asia/Yakutsk'
        WHEN 'yukon standard time' THEN 'America/Whitehorse'
    END;
    IF zone IS NULL THEN
        RAISE EXCEPTION 'The time zone parameter ''%'' provided to AT TIME ZONE cannot be found in the internal list of supported time zones.', name
            USING ERRCODE = 'invalid_parameter_value';
    END IF;
    RETURN zone;
END
$$;

-- A local time that happens twice (clocks going back, by an hour, or half an hour on Lord Howe) is
-- the earlier of the two in SQL Server; PostgreSQL would take the later one.
CREATE OR REPLACE FUNCTION {schema}.at_time_zone(x timestamp, zone text) RETURNS timestamptz
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT CASE
    WHEN (later - interval '1 hour') AT TIME ZONE name = x THEN later - interval '1 hour'
    WHEN (later - interval '30 minutes') AT TIME ZONE name = x THEN later - interval '30 minutes'
    ELSE later
END
FROM (SELECT x AT TIME ZONE name AS later, name FROM (SELECT {schema}.time_zone(zone) AS name) AS z) AS t
$$;

CREATE OR REPLACE FUNCTION {schema}.at_time_zone(x timestamptz, zone text) RETURNS timestamptz
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT CASE WHEN {schema}.time_zone(zone) IS NOT NULL THEN x END
$$;

CREATE OR REPLACE FUNCTION {schema}.offset_interval(minutes integer) RETURNS interval
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT make_interval(mins => minutes)
$$;

CREATE OR REPLACE FUNCTION {schema}.offset_interval(offset_text text) RETURNS interval
LANGUAGE plpgsql IMMUTABLE PARALLEL SAFE AS $$
BEGIN
    IF offset_text IS NULL THEN
        RETURN NULL;
    END IF;
    IF offset_text !~ '^[+-][0-9][0-9]:[0-9][0-9]$' THEN
        RAISE EXCEPTION 'The datepart tzoffset value % is not an offset such as +05:30.', offset_text USING ERRCODE = 'invalid_parameter_value';
    END IF;
    RETURN (CASE WHEN left(offset_text, 1) = '-' THEN -1 ELSE 1 END)
        * make_interval(hours => substr(offset_text, 2, 2)::integer, mins => substr(offset_text, 5, 2)::integer);
END
$$;
