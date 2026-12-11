SELECT regexp_replace(CAST('a1b2' AS text), '[0-9]', CAST('X' AS text), 'g') AS all_of_them, regexp_replace(CAST('a1b2' AS text), '[0-9]', CAST('X' AS text), '') AS first_only, regexp_count(CAST(name AS text), CAST(pattern AS text), 1, 'p') AS by_column
FROM (SELECT 'a1' AS name, '[0-9]' AS pattern) AS t;

-- untranslated
