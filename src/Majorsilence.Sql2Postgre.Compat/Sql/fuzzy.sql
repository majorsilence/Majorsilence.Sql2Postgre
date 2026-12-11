-- SQL Server 2025's fuzzy string matching. The strings are compared character by character as
-- they are given: the caller lower-cases both under a case-insensitive collation.
--
-- EDIT_DISTANCE(a, b[, maximum]): the optimal string alignment distance (insertions, deletions,
-- substitutions, and swaps of two adjacent characters, no substring edited twice): 'ab' to 'ba'
-- is 1, 'ca' to 'abc' is 3. Past a maximum of 0 or more the answer is the maximum + 1; a negative
-- maximum is no limit.
CREATE OR REPLACE FUNCTION {schema}.edit_distance(a text, b text) RETURNS integer
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    s text[] := string_to_array(a, NULL);
    t text[] := string_to_array(b, NULL);
    m integer := coalesce(array_length(s, 1), 0);
    n integer := coalesce(array_length(t, 1), 0);
    before_previous integer[];
    previous integer[];
    cur integer[];
BEGIN
    IF m = 0 OR n = 0 THEN
        RETURN m + n;
    END IF;
    -- Row i of the distance table, column j at index j + 1.
    previous := ARRAY(SELECT generate_series(0, n));
    FOR i IN 1..m LOOP
        cur := array_fill(0, ARRAY[n + 1]);
        cur[1] := i;
        FOR j IN 1..n LOOP
            cur[j + 1] := least(previous[j + 1] + 1, cur[j] + 1, previous[j] + CASE WHEN s[i] = t[j] THEN 0 ELSE 1 END);
            IF i > 1 AND j > 1 AND s[i] = t[j - 1] AND s[i - 1] = t[j] THEN
                cur[j + 1] := least(cur[j + 1], before_previous[j - 1] + 1);
            END IF;
        END LOOP;
        before_previous := previous;
        previous := cur;
    END LOOP;
    RETURN previous[n + 1];
END
$$;

CREATE OR REPLACE FUNCTION {schema}.edit_distance(a text, b text, maximum integer) RETURNS integer
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
SELECT CASE WHEN maximum >= 0 AND d > maximum THEN maximum + 1 ELSE d END
FROM (SELECT {schema}.edit_distance(a, b) AS d) AS e
$$;

-- EDIT_DISTANCE_SIMILARITY(a, b): (1 - distance / the longer length) * 100, rounded; 100 for two
-- empty strings.
CREATE OR REPLACE FUNCTION {schema}.edit_distance_similarity(a text, b text) RETURNS integer
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
SELECT CASE WHEN greatest(length(a), length(b)) = 0 THEN 100
    ELSE round((1 - {schema}.edit_distance(a, b)::numeric / greatest(length(a), length(b))) * 100)::integer END
$$;

-- The Jaro-Winkler similarity, 0 to 1: matches within half the longer length less one, half the
-- out-of-order matches as transpositions, and a common prefix of up to 4 characters weighted 0.1.
-- 1 for two empty strings, 0 when one is empty.
CREATE OR REPLACE FUNCTION {schema}.jaro_winkler(a text, b text) RETURNS double precision
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    s text[] := string_to_array(a, NULL);
    t text[] := string_to_array(b, NULL);
    m integer := coalesce(array_length(s, 1), 0);
    n integer := coalesce(array_length(t, 1), 0);
    reach integer;
    s_matched boolean[];
    t_matched boolean[];
    matches integer := 0;
    out_of_order integer := 0;
    k integer := 1;
    prefix integer := 0;
    jaro double precision;
BEGIN
    IF m = 0 AND n = 0 THEN
        RETURN 1;
    ELSIF m = 0 OR n = 0 THEN
        RETURN 0;
    END IF;
    reach := greatest(greatest(m, n) / 2 - 1, 0);
    s_matched := array_fill(false, ARRAY[m]);
    t_matched := array_fill(false, ARRAY[n]);
    FOR i IN 1..m LOOP
        FOR j IN greatest(1, i - reach)..least(n, i + reach) LOOP
            IF NOT t_matched[j] AND s[i] = t[j] THEN
                s_matched[i] := true;
                t_matched[j] := true;
                matches := matches + 1;
                EXIT;
            END IF;
        END LOOP;
    END LOOP;
    IF matches = 0 THEN
        RETURN 0;
    END IF;
    FOR i IN 1..m LOOP
        IF s_matched[i] THEN
            WHILE NOT t_matched[k] LOOP
                k := k + 1;
            END LOOP;
            IF s[i] <> t[k] THEN
                out_of_order := out_of_order + 1;
            END IF;
            k := k + 1;
        END IF;
    END LOOP;
    jaro := (matches::double precision / m + matches::double precision / n + (matches - out_of_order / 2.0) / matches) / 3;
    WHILE prefix < least(4, m, n) AND s[prefix + 1] = t[prefix + 1] LOOP
        prefix := prefix + 1;
    END LOOP;
    RETURN jaro + prefix * 0.1 * (1 - jaro);
END
$$;
