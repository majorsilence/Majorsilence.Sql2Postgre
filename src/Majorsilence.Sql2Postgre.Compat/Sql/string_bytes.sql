-- A string's bytes as SQL Server stores them, and the string that bytes are: nchar and nvarchar
-- as UTF-16LE, char and varchar in the collation's code page. PostgreSQL's cast between text and
-- bytea reads and writes an escaped form instead.
CREATE OR REPLACE FUNCTION {schema}.to_utf16le(s text) RETURNS bytea
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
BEGIN
    IF octet_length(s) = length(s) THEN    -- ASCII: each byte followed by 00
        RETURN decode(regexp_replace(encode(convert_to(s, 'UTF8'), 'hex'), '(..)', '\100', 'g'), 'hex');
    END IF;
    RETURN (
        SELECT decode(string_agg(lpad(to_hex(u & 255), 2, '0') || lpad(to_hex(u >> 8), 2, '0'), '' ORDER BY i, part), 'hex')
        FROM string_to_table(s, NULL) WITH ORDINALITY AS t(ch, i)
        CROSS JOIN LATERAL (SELECT ascii(t.ch) AS cp) AS c
        CROSS JOIN LATERAL (
            SELECT 1 AS part, CASE WHEN c.cp < 65536 THEN c.cp ELSE 55296 + ((c.cp - 65536) >> 10) END AS u
            UNION ALL
            SELECT 2, 56320 + ((c.cp - 65536) & 1023) WHERE c.cp >= 65536) AS units);
END
$$;

-- An odd last byte is followed by 00, as SQL Server converts it. U+0000 and a surrogate without
-- its pair have no form in PostgreSQL's text and fail.
CREATE OR REPLACE FUNCTION {schema}.from_utf16le(data bytea) RETURNS text
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    src bytea := data || CASE WHEN octet_length(data) % 2 = 1 THEN decode('00', 'hex') ELSE ''::bytea END;
    hex text := encode(src, 'hex');
    parts text[] := '{}';
    i int := 0;
    u int;
    low int;
BEGIN
    IF hex ~ '^([0-7][0-9a-f]00)*$' THEN    -- ASCII
        RETURN convert_from(decode(regexp_replace(hex, '(..)00', '\1', 'g'), 'hex'), 'UTF8');
    END IF;
    WHILE i < octet_length(src) LOOP
        u := get_byte(src, i) + 256 * get_byte(src, i + 1);
        i := i + 2;
        IF u BETWEEN 55296 AND 56319 AND i < octet_length(src) THEN
            low := get_byte(src, i) + 256 * get_byte(src, i + 1);
            IF low BETWEEN 56320 AND 57343 THEN
                u := 65536 + ((u - 55296) << 10) + (low - 56320);
                i := i + 2;
            END IF;
        END IF;
        parts := array_append(parts, chr(u));
    END LOOP;
    RETURN array_to_string(parts, '');
END
$$;

-- char and varchar: the code page is a PostgreSQL encoding name (WIN1252, UTF8). A character the
-- code page lacks fails, where SQL Server would write ? or a best fit.
CREATE OR REPLACE FUNCTION {schema}.to_codepage(s text, codepage text) RETURNS bytea
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_to(s, codepage)
$$;

CREATE OR REPLACE FUNCTION {schema}.from_codepage(data bytea, codepage text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_from(data, codepage)
$$;
