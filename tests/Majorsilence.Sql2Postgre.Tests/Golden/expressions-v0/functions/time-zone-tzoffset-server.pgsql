CAST(extract(epoch FROM (localtimestamp - now() AT TIME ZONE 'UTC')) / 60 AS integer)
