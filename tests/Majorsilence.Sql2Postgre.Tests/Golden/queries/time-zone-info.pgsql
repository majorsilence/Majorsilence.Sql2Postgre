SELECT name, current_utc_offset, is_currently_dst
FROM mssql_compat.sys_time_zone_info AS time_zone_info
WHERE name LIKE '%Standard Time'
ORDER BY name NULLS FIRST;
