-- sql2pg: phase Schemas

-- sql2pg:object Schema mssql_compat status=Converted
CREATE SCHEMA IF NOT EXISTS mssql_compat;

-- sql2pg: phase Compat

-- sql2pg:object Function mssql_compat.gzip status=Converted
-- COMPRESS and DECOMPRESS: gzip (RFC 1952) around DEFLATE (RFC 1951), in PL/pgSQL.
-- gzip_crc32 is the CRC-32 of RFC 1952.
CREATE OR REPLACE FUNCTION mssql_compat.gzip_crc32(data bytea) RETURNS bigint
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    tab constant bigint[] := ARRAY[
        0,1996959894,3993919788,2567524794,124634137,1886057615,3915621685,2657392035,
        249268274,2044508324,3772115230,2547177864,162941995,2125561021,3887607047,2428444049,
        498536548,1789927666,4089016648,2227061214,450548861,1843258603,4107580753,2211677639,
        325883990,1684777152,4251122042,2321926636,335633487,1661365465,4195302755,2366115317,
        997073096,1281953886,3579855332,2724688242,1006888145,1258607687,3524101629,2768942443,
        901097722,1119000684,3686517206,2898065728,853044451,1172266101,3705015759,2882616665,
        651767980,1373503546,3369554304,3218104598,565507253,1454621731,3485111705,3099436303,
        671266974,1594198024,3322730930,2970347812,795835527,1483230225,3244367275,3060149565,
        1994146192,31158534,2563907772,4023717930,1907459465,112637215,2680153253,3904427059,
        2013776290,251722036,2517215374,3775830040,2137656763,141376813,2439277719,3865271297,
        1802195444,476864866,2238001368,4066508878,1812370925,453092731,2181625025,4111451223,
        1706088902,314042704,2344532202,4240017532,1658658271,366619977,2362670323,4224994405,
        1303535960,984961486,2747007092,3569037538,1256170817,1037604311,2765210733,3554079995,
        1131014506,879679996,2909243462,3663771856,1141124467,855842277,2852801631,3708648649,
        1342533948,654459306,3188396048,3373015174,1466479909,544179635,3110523913,3462522015,
        1591671054,702138776,2966460450,3352799412,1504918807,783551873,3082640443,3233442989,
        3988292384,2596254646,62317068,1957810842,3939845945,2647816111,81470997,1943803523,
        3814918930,2489596804,225274430,2053790376,3826175755,2466906013,167816743,2097651377,
        4027552580,2265490386,503444072,1762050814,4150417245,2154129355,426522225,1852507879,
        4275313526,2312317920,282753626,1742555852,4189708143,2394877945,397917763,1622183637,
        3604390888,2714866558,953729732,1340076626,3518719985,2797360999,1068828381,1219638859,
        3624741850,2936675148,906185462,1090812512,3747672003,2825379669,829329135,1181335161,
        3412177804,3160834842,628085408,1382605366,3423369109,3138078467,570562233,1426400815,
        3317316542,2998733608,733239954,1555261956,3268935591,3050360625,752459403,1541320221,
        2607071920,3965973030,1969922972,40735498,2617837225,3943577151,1913087877,83908371,
        2512341634,3803740692,2075208622,213261112,2463272603,3855990285,2094854071,198958881,
        2262029012,4057260610,1759359992,534414190,2176718541,4139329115,1873836001,414664567,
        2282248934,4279200368,1711684554,285281116,2405801727,4167216745,1634467795,376229701,
        2685067896,3608007406,1308918612,956543938,2808555105,3495958263,1231636301,1047427035,
        2932959818,3654703836,1088359270,936918000,2847714899,3736837829,1202900863,817233897,
        3183342108,3401237130,1404277552,615818150,3134207493,3453421203,1423857449,601450431,
        3009837614,3294710456,1567103746,711928724,3020668471,3272380065,1510334235,755167117];
    src bytea := data || ''::bytea;
    crc bigint := 4294967295;
BEGIN
    FOR i IN 0 .. octet_length(src) - 1 LOOP
        crc := tab[((crc # get_byte(src, i)) & 255)::int + 1] # (crc >> 8);
    END LOOP;
    RETURN crc # 4294967295;
END
$$;

-- A canonical Huffman code from its code lengths (RFC 1951 3.2.2): the number of codes of each
-- length 1 to 15, then the symbols ordered by code. NULL when the lengths allow no such code.
CREATE OR REPLACE FUNCTION mssql_compat.gzip_huffman(lengths int[]) RETURNS int[]
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    counts int[] := array_fill(0, ARRAY[15]);
    offsets int[] := array_fill(0, ARRAY[15]);
    result int[];
    len int;
    space int := 1;
    used int := 0;
BEGIN
    FOREACH len IN ARRAY lengths LOOP
        IF len > 0 THEN
            counts[len] := counts[len] + 1;
        END IF;
    END LOOP;
    FOR i IN 1 .. 15 LOOP
        space := space * 2 - counts[i];
        IF space < 0 THEN
            RETURN NULL;
        END IF;
        offsets[i] := 16 + used;
        used := used + counts[i];
    END LOOP;
    result := counts || array_fill(0, ARRAY[used]);
    FOR symbol IN 0 .. cardinality(lengths) - 1 LOOP
        len := lengths[symbol + 1];
        IF len > 0 THEN
            result[offsets[len]] := symbol;
            offsets[len] := offsets[len] + 1;
        END IF;
    END LOOP;
    RETURN result;
END
$$;

-- gzip with stored (uncompressed) DEFLATE blocks: DECOMPRESS reads it, only it is not smaller.
-- SQL Server's COMPRESS of no bytes is no bytes.
CREATE OR REPLACE FUNCTION mssql_compat.compress(data bytea) RETURNS bytea
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    src bytea := data || ''::bytea;
    n int := octet_length(data);
    done int := 0;
    size int;
    head bytea;
    parts bytea[] := ARRAY[decode('1f8b0800000000000400', 'hex')];
    tail bytea := decode('0000000000000000', 'hex');
    crc bigint;
BEGIN
    IF n = 0 THEN
        RETURN src;
    END IF;
    WHILE done < n LOOP
        size := least(65535, n - done);
        head := decode('0000000000', 'hex');
        head := set_byte(head, 0, CASE WHEN done + size = n THEN 1 ELSE 0 END);
        head := set_byte(head, 1, size & 255);
        head := set_byte(head, 2, size >> 8);
        head := set_byte(head, 3, (65535 - size) & 255);
        head := set_byte(head, 4, (65535 - size) >> 8);
        parts := parts || (head || substring(src FROM done + 1 FOR size));
        done := done + size;
    END LOOP;
    crc := mssql_compat.gzip_crc32(src);
    FOR i IN 0 .. 3 LOOP
        tail := set_byte(tail, i, ((crc >> (8 * i)) & 255)::int);
        tail := set_byte(tail, 4 + i, ((n::bigint >> (8 * i)) & 255)::int);
    END LOOP;
    parts := parts || tail;
    RETURN (SELECT string_agg(p, ''::bytea ORDER BY i) FROM unnest(parts) WITH ORDINALITY AS t(p, i));
END
$$;

-- As SQL Server's DECOMPRESS: no bytes give no bytes; a stream that ends early gives NULL; data
-- that is not gzip or not DEFLATE fails (error 9826); the CRC-32 and the length are checked when
-- all eight trailer bytes are there; what follows them is ignored.
CREATE OR REPLACE FUNCTION mssql_compat.decompress(data bytea) RETURNS bytea
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    corrupt constant text := 'Uncompressed or corrupted data passed as argument to DECOMPRESS builtin.';
    -- Length codes 257..285 and distance codes 0..29 (RFC 1951 3.2.5), and the order the code
    -- length code's lengths come in (3.2.7).
    length_base constant int[] := ARRAY[3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258];
    length_extra constant int[] := ARRAY[0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0];
    distance_base constant int[] := ARRAY[1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577];
    distance_extra constant int[] := ARRAY[0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13];
    code_order constant int[] := ARRAY[16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15];
    src bytea := data || ''::bytea;
    n int := octet_length(data);
    pos int := 10;            -- the next byte to read
    bits int := 0;            -- bits read and not yet used, the next one lowest
    held int := 0;            -- how many
    flags int;
    final int := 0;
    kind int;
    need int;
    literals int[];           -- gzip_huffman of the block's literal/length code
    distances int[];
    lengths_code int[];
    lens int[];
    literal_count int;
    distance_count int;
    code int;
    first int;
    idx int;
    symbol int;
    length int;
    distance int;
    previous int;
    repeats int;
    output int[] := '{}';
    produced int := 0;
    result bytea;
    crc bigint := 0;
    size bigint := 0;
BEGIN
    IF n = 0 THEN
        RETURN src;
    END IF;
    IF get_byte(src, 0) <> 31 OR (n > 1 AND get_byte(src, 1) <> 139) OR (n > 2 AND get_byte(src, 2) <> 8) THEN
        RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
    END IF;
    IF n < 10 THEN
        RETURN NULL;
    END IF;
    flags := get_byte(src, 3);
    IF flags & 4 <> 0 THEN    -- an extra field
        IF pos + 2 > n THEN
            RETURN NULL;
        END IF;
        pos := pos + 2 + get_byte(src, pos) + 256 * get_byte(src, pos + 1);
    END IF;
    FOR flag IN 3 .. 4 LOOP   -- a file name, a comment: each ends with a zero byte
        IF flags & (1 << flag) <> 0 THEN
            WHILE pos < n AND get_byte(src, pos) <> 0 LOOP
                pos := pos + 1;
            END LOOP;
            pos := pos + 1;
        END IF;
    END LOOP;
    IF flags & 2 <> 0 THEN    -- a header CRC
        pos := pos + 2;
    END IF;

    WHILE final = 0 LOOP
        WHILE held < 3 LOOP
            IF pos >= n THEN
                RETURN NULL;
            END IF;
            bits := bits | (get_byte(src, pos) << held);
            held := held + 8;
            pos := pos + 1;
        END LOOP;
        final := bits & 1;
        kind := (bits >> 1) & 3;
        bits := bits >> 3;
        held := held - 3;

        IF kind = 0 THEN      -- stored: starts at the next byte
            bits := 0;
            held := 0;
            IF pos + 4 > n THEN
                RETURN NULL;
            END IF;
            length := get_byte(src, pos) + 256 * get_byte(src, pos + 1);
            IF length + get_byte(src, pos + 2) + 256 * get_byte(src, pos + 3) <> 65535 THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            pos := pos + 4;
            IF pos + length > n THEN
                RETURN NULL;
            END IF;
            FOR i IN pos .. pos + length - 1 LOOP
                produced := produced + 1;
                output[produced] := get_byte(src, i);
            END LOOP;
            pos := pos + length;
            CONTINUE;
        ELSIF kind = 1 THEN   -- the fixed codes (3.2.6)
            literals := mssql_compat.gzip_huffman(array_fill(8, ARRAY[144]) || array_fill(9, ARRAY[112])
                || array_fill(7, ARRAY[24]) || array_fill(8, ARRAY[8]));
            distances := mssql_compat.gzip_huffman(array_fill(5, ARRAY[30]));
        ELSIF kind = 2 THEN   -- codes described in the block (3.2.7)
            WHILE held < 14 LOOP
                IF pos >= n THEN
                    RETURN NULL;
                END IF;
                bits := bits | (get_byte(src, pos) << held);
                held := held + 8;
                pos := pos + 1;
            END LOOP;
            literal_count := (bits & 31) + 257;
            distance_count := ((bits >> 5) & 31) + 1;
            need := ((bits >> 10) & 15) + 4;
            bits := bits >> 14;
            held := held - 14;
            lens := array_fill(0, ARRAY[19]);
            FOR i IN 1 .. need LOOP
                WHILE held < 3 LOOP
                    IF pos >= n THEN
                        RETURN NULL;
                    END IF;
                    bits := bits | (get_byte(src, pos) << held);
                    held := held + 8;
                    pos := pos + 1;
                END LOOP;
                lens[code_order[i] + 1] := bits & 7;
                bits := bits >> 3;
                held := held - 3;
            END LOOP;
            lengths_code := mssql_compat.gzip_huffman(lens);
            IF lengths_code IS NULL THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            lens := '{}';
            previous := NULL;
            WHILE cardinality(lens) < literal_count + distance_count LOOP
                code := 0;
                first := 0;
                idx := 16;
                symbol := NULL;
                FOR len IN 1 .. 15 LOOP
                    IF held = 0 THEN
                        IF pos >= n THEN
                            RETURN NULL;
                        END IF;
                        bits := get_byte(src, pos);
                        held := 8;
                        pos := pos + 1;
                    END IF;
                    code := code | (bits & 1);
                    bits := bits >> 1;
                    held := held - 1;
                    IF code - first < lengths_code[len] THEN
                        symbol := lengths_code[idx + code - first];
                        EXIT;
                    END IF;
                    idx := idx + lengths_code[len];
                    first := (first + lengths_code[len]) << 1;
                    code := code << 1;
                END LOOP;
                IF symbol IS NULL OR (symbol = 16 AND previous IS NULL) THEN
                    RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
                END IF;
                IF symbol < 16 THEN
                    previous := symbol;
                    lens := array_append(lens, symbol);
                    CONTINUE;
                END IF;
                -- 16 repeats the previous length 3-6 times, 17 and 18 repeat zero 3-10 and 11-138 times.
                need := CASE symbol WHEN 16 THEN 2 WHEN 17 THEN 3 ELSE 7 END;
                WHILE held < need LOOP
                    IF pos >= n THEN
                        RETURN NULL;
                    END IF;
                    bits := bits | (get_byte(src, pos) << held);
                    held := held + 8;
                    pos := pos + 1;
                END LOOP;
                repeats := (bits & ((1 << need) - 1)) + CASE symbol WHEN 18 THEN 11 ELSE 3 END;
                bits := bits >> need;
                held := held - need;
                IF symbol <> 16 THEN
                    previous := 0;
                END IF;
                lens := lens || array_fill(previous, ARRAY[repeats]);
            END LOOP;
            IF cardinality(lens) > literal_count + distance_count THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            literals := mssql_compat.gzip_huffman(lens[1 : literal_count]);
            distances := mssql_compat.gzip_huffman(lens[literal_count + 1 : literal_count + distance_count]);
        ELSE
            RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
        END IF;
        IF literals IS NULL OR distances IS NULL THEN
            RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
        END IF;

        LOOP                  -- the block's literals and (length, distance) pairs
            code := 0;
            first := 0;
            idx := 16;
            symbol := NULL;
            FOR len IN 1 .. 15 LOOP
                IF held = 0 THEN
                    IF pos >= n THEN
                        RETURN NULL;
                    END IF;
                    bits := get_byte(src, pos);
                    held := 8;
                    pos := pos + 1;
                END IF;
                code := code | (bits & 1);
                bits := bits >> 1;
                held := held - 1;
                IF code - first < literals[len] THEN
                    symbol := literals[idx + code - first];
                    EXIT;
                END IF;
                idx := idx + literals[len];
                first := (first + literals[len]) << 1;
                code := code << 1;
            END LOOP;
            IF symbol < 256 THEN
                produced := produced + 1;
                output[produced] := symbol;
                CONTINUE;
            END IF;
            EXIT WHEN symbol = 256;
            IF symbol IS NULL OR symbol > 285 THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            need := length_extra[symbol - 256];
            WHILE held < need LOOP
                IF pos >= n THEN
                    RETURN NULL;
                END IF;
                bits := bits | (get_byte(src, pos) << held);
                held := held + 8;
                pos := pos + 1;
            END LOOP;
            length := length_base[symbol - 256] + (bits & ((1 << need) - 1));
            bits := bits >> need;
            held := held - need;

            code := 0;
            first := 0;
            idx := 16;
            symbol := NULL;
            FOR len IN 1 .. 15 LOOP
                IF held = 0 THEN
                    IF pos >= n THEN
                        RETURN NULL;
                    END IF;
                    bits := get_byte(src, pos);
                    held := 8;
                    pos := pos + 1;
                END IF;
                code := code | (bits & 1);
                bits := bits >> 1;
                held := held - 1;
                IF code - first < distances[len] THEN
                    symbol := distances[idx + code - first];
                    EXIT;
                END IF;
                idx := idx + distances[len];
                first := (first + distances[len]) << 1;
                code := code << 1;
            END LOOP;
            IF symbol IS NULL OR symbol > 29 THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            need := distance_extra[symbol + 1];
            WHILE held < need LOOP
                IF pos >= n THEN
                    RETURN NULL;
                END IF;
                bits := bits | (get_byte(src, pos) << held);
                held := held + 8;
                pos := pos + 1;
            END LOOP;
            distance := distance_base[symbol + 1] + (bits & ((1 << need) - 1));
            bits := bits >> need;
            held := held - need;
            IF distance > produced THEN
                RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
            END IF;
            FOR i IN 1 .. length LOOP
                produced := produced + 1;
                output[produced] := output[produced - distance];
            END LOOP;
        END LOOP;
    END LOOP;

    SELECT coalesce(decode(string_agg(lpad(to_hex(b), 2, '0'), ''), 'hex'), ''::bytea) INTO result FROM unnest(output) AS t(b);
    IF n - pos >= 8 THEN
        FOR i IN 0 .. 3 LOOP
            crc := crc | (get_byte(src, pos + i)::bigint << (8 * i));
            size := size | (get_byte(src, pos + 4 + i)::bigint << (8 * i));
        END LOOP;
        IF crc <> mssql_compat.gzip_crc32(result) OR size <> produced THEN
            RAISE EXCEPTION '%', corrupt USING ERRCODE = 'data_corrupted';
        END IF;
    END IF;
    RETURN result;
END
$$;

-- sql2pg:object Function mssql_compat.string_bytes status=Converted
-- A string's bytes as SQL Server stores them, and the string that bytes are: nchar and nvarchar
-- as UTF-16LE, char and varchar in the collation's code page. PostgreSQL's cast between text and
-- bytea reads and writes an escaped form instead.
CREATE OR REPLACE FUNCTION mssql_compat.to_utf16le(s text) RETURNS bytea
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
CREATE OR REPLACE FUNCTION mssql_compat.from_utf16le(data bytea) RETURNS text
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
CREATE OR REPLACE FUNCTION mssql_compat.best_fit_1252(s text) RETURNS text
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
CREATE OR REPLACE FUNCTION mssql_compat.to_codepage(s text, codepage text) RETURNS bytea
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_to(CASE WHEN codepage = 'WIN1252' THEN mssql_compat.best_fit_1252(s) ELSE s END, codepage)
$$;

CREATE OR REPLACE FUNCTION mssql_compat.from_codepage(data bytea, codepage text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT convert_from(data, codepage)
$$;

-- sql2pg: phase Tables

-- sql2pg:object Table public.reading status=ConvertedWithWarnings
CREATE TABLE public.reading (
    id integer NOT NULL,
    iscompressed boolean NOT NULL,
    fulldata varchar(1000),
    compresseddata bytea,
    note varchar(50),
    code char(4),
    packed bytea GENERATED ALWAYS AS (mssql_compat.compress(mssql_compat.to_codepage(note, 'WIN1252'))) STORED,
    hash bytea GENERATED ALWAYS AS (substring(mssql_compat.to_codepage(note, 'WIN1252') from 1 for 20)) STORED
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object View public.casts status=ConvertedWithWarnings
CREATE VIEW public.casts AS
SELECT mssql_compat.to_utf16le(fulldata) AS u, substring(mssql_compat.to_codepage(note, 'WIN1252') from 1 for 8) AS v, substring((mssql_compat.to_codepage(rpad(code, 4), 'WIN1252') || decode(repeat('00', 6), 'hex')) from 1 for 6) AS b, CAST(mssql_compat.from_codepage(compresseddata, 'WIN1252') AS varchar(20)) AS s, CAST(mssql_compat.from_utf16le(compresseddata) AS text) AS n, CAST(mssql_compat.from_utf16le(compresseddata) AS varchar(10)) AS t, CAST(mssql_compat.from_utf16le(substr(compresseddata, 1, 4)) AS varchar(2)) AS head, octet_length(mssql_compat.compress(CAST('\x0102' AS bytea))) AS len, mssql_compat.decompress(compresseddata) AS raw, compresseddata || CAST('\x00' AS bytea) AS longer
FROM public.reading;

-- sql2pg:object Procedure public.implicit status=ConvertedWithWarnings
CREATE PROCEDURE public.implicit(id integer, INOUT result_set_1 refcursor DEFAULT NULL, INOUT result_set_2 refcursor DEFAULT NULL)
LANGUAGE plpgsql
AS $$
#variable_conflict use_column
DECLARE
    v_s varchar(100);
    v_v varchar(100);
BEGIN
    v_s := CAST(mssql_compat.from_utf16le(mssql_compat.decompress((SELECT compresseddata FROM public.reading WHERE id = implicit.id))) AS varchar(100));
    v_v := CAST(mssql_compat.from_codepage(CAST('\x4142' AS bytea), 'WIN1252') AS varchar(100));
    UPDATE public.reading
    SET fulldata = mssql_compat.from_utf16le(mssql_compat.decompress(compresseddata))
    WHERE id = implicit.id;
    INSERT INTO public.reading (id, iscompressed, note)
    SELECT id + 1000, false, mssql_compat.from_codepage(mssql_compat.decompress(compresseddata), 'WIN1252')
    FROM public.reading
    WHERE id = implicit.id;
    OPEN result_set_1 FOR SELECT COALESCE(fulldata, mssql_compat.from_utf16le(mssql_compat.decompress(compresseddata))) AS a, COALESCE(fulldata, mssql_compat.from_utf16le(CAST('\x4100' AS bytea))) AS b, concat(note, mssql_compat.from_codepage(CAST('\x4344' AS bytea), 'WIN1252')) AS c, concat('x', mssql_compat.from_utf16le(CAST('\x4100' AS bytea))) AS d
        FROM public.reading
        WHERE id = implicit.id;
    OPEN result_set_2 FOR SELECT v_s AS s, v_v AS v;
END;
$$;

-- sql2pg:object View public.readings status=Converted
CREATE VIEW public.readings AS
SELECT id, CASE WHEN iscompressed <> false THEN CAST(mssql_compat.from_utf16le(mssql_compat.decompress(compresseddata)) AS varchar(1000)) ELSE fulldata END AS fulldata
FROM public.reading;

-- sql2pg:object Procedure public.record status=ConvertedWithWarnings
CREATE PROCEDURE public.record(id integer, data varchar(1000), iscompressed boolean)
LANGUAGE plpgsql
AS $$
#variable_conflict use_column
BEGIN
    INSERT INTO public.reading (id, iscompressed, fulldata, compresseddata)
    VALUES (record.id, record.iscompressed, CASE WHEN record.iscompressed = false THEN record.data END, CASE WHEN record.iscompressed <> false THEN mssql_compat.compress(mssql_compat.to_utf16le(record.data)) END);
END;
$$;

-- sql2pg:object Procedure public.unknown status=Manual
CREATE FUNCTION public.unknown()
RETURNS TABLE (column1 bytea)
LANGUAGE plpgsql
STABLE
AS $$
#variable_conflict use_column
BEGIN
    /* sql2pg:untranslated S2P3001
    SELECT COMPRESS(1);
    */
END;
$$;

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.reading.reading_pkey status=Converted
ALTER TABLE public.reading ADD CONSTRAINT reading_pkey PRIMARY KEY (id);
