-- REGEXP_MATCHES(s, pattern[, flags]) (SQL Server 2025): a row for each match, numbered from 1,
-- with its first and last positions (both 1-based, the last inclusive), its text, and each capture
-- group's value, start and length as a JSON array: the whole match when the pattern has no
-- groups, and nulls for a group that took no part. The caller counts the pattern's groups.
CREATE OR REPLACE FUNCTION {schema}.regexp_match_rows(s text, p text, flags text, groups integer)
RETURNS TABLE (match_id bigint, start_position integer, end_position integer, match_value text, substring_matches json)
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
SELECT n::bigint,
    regexp_instr(s, p, 1, n, 0, flags),
    regexp_instr(s, p, 1, n, 1, flags) - 1,
    regexp_substr(s, p, 1, n, flags),
    (SELECT json_agg(json_build_object('value', v, 'start', CASE WHEN v IS NOT NULL THEN regexp_instr(s, p, 1, n, 0, flags, g) END, 'length', length(v)) ORDER BY g)
     FROM generate_series(CASE WHEN groups = 0 THEN 0 ELSE 1 END, groups) AS g,
         LATERAL (SELECT regexp_substr(s, p, 1, n, flags, g) AS v) AS sub)
FROM generate_series(1, regexp_count(s, p, 1, flags)) AS n
$$;
