SELECT current_date AS today, CAST(current_date + 1 * interval '1 day' AS date) AS tomorrow, current_user AS who, current_user AS login;
