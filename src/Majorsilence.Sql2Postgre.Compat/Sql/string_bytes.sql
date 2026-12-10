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

-- A string as SQL Server stores it in a char or varchar of code page 1252: a character the code
-- page lacks is its best fit (as SQL Server 2022 gives it) or ?, and ?? for one outside the Basic
-- Multilingual Plane, which is two UTF-16 units there.
CREATE OR REPLACE FUNCTION {schema}.best_fit_1252(s text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
SELECT CASE WHEN s !~ '[^\u0001-\u007F]' THEN s ELSE
    regexp_replace(regexp_replace(translate(s,
        E'\u0100\u0101\u0102\u0103\u0104\u0105\u0106\u0107\u0108\u0109\u010A\u010B\u010C\u010D\u010E\u010F\u0110\u0111'
         '\u0112\u0113\u0114\u0115\u0116\u0117\u0118\u0119\u011A\u011B\u011C\u011D\u011E\u011F\u0120\u0121\u0122\u0123'
         '\u0124\u0125\u0126\u0127\u0128\u0129\u012A\u012B\u012C\u012D\u012E\u012F\u0130\u0131\u0134\u0135\u0136\u0137'
         '\u0139\u013A\u013B\u013C\u013D\u013E\u0141\u0142\u0143\u0144\u0145\u0146\u0147\u0148\u014C\u014D\u014E\u014F'
         '\u0150\u0151\u0154\u0155\u0156\u0157\u0158\u0159\u015A\u015B\u015C\u015D\u015E\u015F\u0162\u0163\u0164\u0165'
         '\u0166\u0167\u0168\u0169\u016A\u016B\u016C\u016D\u016E\u016F\u0170\u0171\u0172\u0173\u0174\u0175\u0176\u0177'
         '\u0179\u017A\u017B\u017C\u0180\u0189\u0191\u0197\u019A\u019F\u01A0\u01A1\u01AB\u01AE\u01AF\u01B0\u01B6\u01C0'
         '\u01C3\u01CD\u01CE\u01CF\u01D0\u01D1\u01D2\u01D3\u01D4\u01D5\u01D6\u01D7\u01D8\u01D9\u01DA\u01DB\u01DC\u01DE'
         '\u01DF\u01E4\u01E5\u01E6\u01E7\u01E8\u01E9\u01EA\u01EB\u01EC\u01ED\u01F0\u0261\u02B9\u02BA\u02BC\u02C4\u02C8'
         '\u02C9\u02CA\u02CB\u02CD\u02DA\u0300\u0301\u0302\u0303\u0304\u0305\u0308\u030A\u030E\u0327\u0331\u0332\u037E'
         '\u0393\u0398\u03A3\u03A6\u03A9\u03B1\u03B2\u03B4\u03B5\u03BC\u03C0\u03C3\u03C4\u03C6\u04BB\u0589\u066A\u2000'
         '\u2001\u2002\u2003\u2004\u2005\u2006\u2010\u2011\u2017\u2024\u2032\u2035\u2044\u2070\u2074\u2075\u2076\u2077'
         '\u2078\u207F\u2080\u2081\u2082\u2083\u2084\u2085\u2086\u2087\u2088\u2089\u20A1\u20A4\u20A7\u2102\u2107\u210A'
         '\u210B\u210C\u210D\u210E\u2110\u2111\u2112\u2113\u2115\u2118\u2119\u211A\u211B\u211C\u211D\u2124\u2128\u212A'
         '\u212B\u212C\u212D\u212E\u212F\u2130\u2131\u2133\u2134\u2205\u2212\u2213\u2215\u2216\u2217\u2218\u2219\u221A'
         '\u221E\u2223\u2229\u2236\u223C\u2248\u2261\u2264\u2265\u226A\u226B\u22C5\u2302\u2303\u2310\u2320\u2321\u2329'
         '\u232A\u2500\u2502\u250C\u2510\u2514\u2518\u251C\u2524\u252C\u2534\u253C\u2550\u2551\u2552\u2553\u2554\u2555'
         '\u2556\u2557\u2558\u2559\u255A\u255B\u255C\u255D\u255E\u255F\u2560\u2561\u2562\u2563\u2564\u2565\u2566\u2567'
         '\u2568\u2569\u256A\u256B\u256C\u2580\u2584\u2588\u258C\u2590\u2591\u2592\u2593\u25A0\u263C\u2758\u3000\u3008'
         '\u3009\u300A\u300B\u301A\u301B\u30FB\uFF01\uFF02\uFF03\uFF04\uFF05\uFF06\uFF07\uFF08\uFF09\uFF0A\uFF0B\uFF0C'
         '\uFF0D\uFF0E\uFF0F\uFF10\uFF11\uFF12\uFF13\uFF14\uFF15\uFF16\uFF17\uFF18\uFF19\uFF1A\uFF1B\uFF1C\uFF1D\uFF1E'
         '\uFF20\uFF21\uFF22\uFF23\uFF24\uFF25\uFF26\uFF27\uFF28\uFF29\uFF2A\uFF2B\uFF2C\uFF2D\uFF2E\uFF2F\uFF30\uFF31'
         '\uFF32\uFF33\uFF34\uFF35\uFF36\uFF37\uFF38\uFF39\uFF3A\uFF3B\uFF3C\uFF3D\uFF3E\uFF3F\uFF40\uFF41\uFF42\uFF43'
         '\uFF44\uFF45\uFF46\uFF47\uFF48\uFF49\uFF4A\uFF4B\uFF4C\uFF4D\uFF4E\uFF4F\uFF50\uFF51\uFF52\uFF53\uFF54\uFF55'
         '\uFF56\uFF57\uFF58\uFF59\uFF5A\uFF5B\uFF5C\uFF5D\uFF5E',
        E'\u0041\u0061\u0041\u0061\u0041\u0061\u0043\u0063\u0043\u0063\u0043\u0063\u0043\u0063\u0044\u0064\u00D0\u0064'
         '\u0045\u0065\u0045\u0065\u0045\u0065\u0045\u0065\u0045\u0065\u0047\u0067\u0047\u0067\u0047\u0067\u0047\u0067'
         '\u0048\u0068\u0048\u0068\u0049\u0069\u0049\u0069\u0049\u0069\u0049\u0069\u0049\u0069\u004A\u006A\u004B\u006B'
         '\u004C\u006C\u004C\u006C\u004C\u006C\u004C\u006C\u004E\u006E\u004E\u006E\u004E\u006E\u004F\u006F\u004F\u006F'
         '\u004F\u006F\u0052\u0072\u0052\u0072\u0052\u0072\u0053\u0073\u0053\u0073\u0053\u0073\u0054\u0074\u0054\u0074'
         '\u0054\u0074\u0055\u0075\u0055\u0075\u0055\u0075\u0055\u0075\u0055\u0075\u0055\u0075\u0057\u0077\u0059\u0079'
         '\u005A\u007A\u005A\u007A\u0062\u00D0\u0192\u0049\u006C\u004F\u004F\u006F\u0074\u0054\u0055\u0075\u007A\u007C'
         '\u0021\u0041\u0061\u0049\u0069\u004F\u006F\u0055\u0075\u0055\u0075\u0055\u0075\u0055\u0075\u0055\u0075\u0041'
         '\u0061\u0047\u0067\u0047\u0067\u004B\u006B\u004F\u006F\u004F\u006F\u006A\u0067\u0027\u0022\u0027\u005E\u0027'
         '\u00AF\u00B4\u0060\u005F\u00B0\u0060\u00B4\u005E\u007E\u00AF\u00AF\u00A8\u00B0\u0022\u00B8\u005F\u005F\u003B'
         '\u0047\u0054\u0053\u0046\u004F\u0061\u00DF\u0064\u0065\u00B5\u0070\u0073\u0074\u0066\u0068\u003A\u0025\u0020'
         '\u0020\u0020\u0020\u0020\u0020\u0020\u002D\u002D\u003D\u00B7\u0027\u0060\u002F\u00B0\u0034\u0035\u0036\u0037'
         '\u0038\u006E\u0030\u0031\u0032\u0033\u0034\u0035\u0036\u0037\u0038\u0039\u00A2\u00A3\u0050\u0043\u0045\u0067'
         '\u0048\u0048\u0048\u0068\u0049\u0049\u004C\u006C\u004E\u0050\u0050\u0051\u0052\u0052\u0052\u005A\u005A\u004B'
         '\u00C5\u0042\u0043\u0065\u0065\u0045\u0046\u004D\u006F\u00D8\u002D\u00B1\u002F\u005C\u002A\u00B0\u00B7\u0076'
         '\u0038\u007C\u006E\u003A\u007E\u02DC\u003D\u003D\u003D\u00AB\u00BB\u00B7\u00A6\u005E\u00AC\u0028\u0029\u003C'
         '\u003E\u002D\u00A6\u002B\u002B\u002B\u002B\u002B\u00A6\u002D\u002D\u002B\u002D\u00A6\u002B\u002B\u002B\u002B'
         '\u002B\u002B\u002B\u002B\u002B\u002B\u002B\u002B\u00A6\u00A6\u00A6\u00A6\u00A6\u00A6\u002D\u002D\u002D\u002D'
         '\u002D\u002D\u002B\u002B\u002B\u00AF\u005F\u00A6\u00A6\u00A6\u00A6\u00A6\u00A6\u00A6\u00A4\u007C\u0020\u003C'
         '\u003E\u00AB\u00BB\u005B\u005D\u00B7\u0021\u0022\u0023\u0024\u0025\u0026\u0027\u0028\u0029\u002A\u002B\u002C'
         '\u002D\u002E\u002F\u0030\u0031\u0032\u0033\u0034\u0035\u0036\u0037\u0038\u0039\u003A\u003B\u003C\u003D\u003E'
         '\u0040\u0041\u0042\u0043\u0044\u0045\u0046\u0047\u0048\u0049\u004A\u004B\u004C\u004D\u004E\u004F\u0050\u0051'
         '\u0052\u0053\u0054\u0055\u0056\u0057\u0058\u0059\u005A\u005B\u005C\u005D\u005E\u005F\u0060\u0061\u0062\u0063'
         '\u0064\u0065\u0066\u0067\u0068\u0069\u006A\u006B\u006C\u006D\u006E\u006F\u0070\u0071\u0072\u0073\u0074\u0075'
         '\u0076\u0077\u0078\u0079\u007A\u007B\u007C\u007D\u007E'),
        '[\U00010000-\U0010FFFF]', '??', 'g'),
        '[^\u0001-\u007F\u0081\u008D\u008F-\u0090\u009D\u00A0-\u00FF\u0152-\u0153\u0160-\u0161\u0178\u017D-\u017E\u0192\u02C6\u02DC\u2013-\u2014\u2018-\u201A\u201C-\u201E\u2020-\u2022\u2026\u2030\u2039-\u203A\u20AC\u2122]', '?', 'g') END
$$;

-- char and varchar: the code page is a PostgreSQL encoding name (WIN1252, UTF8). A character code
-- page 1252 lacks is written as SQL Server writes it.
CREATE OR REPLACE FUNCTION {schema}.to_codepage(s text, codepage text) RETURNS bytea
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_to(CASE WHEN codepage = 'WIN1252' THEN {schema}.best_fit_1252(s) ELSE s END, codepage)
$$;

CREATE OR REPLACE FUNCTION {schema}.from_codepage(data bytea, codepage text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_from(data, codepage)
$$;
