SELECT CAST('[1,0]' AS vector(2)) <=> CAST('[0,2]' AS vector(2)) AS c, CAST('[1,0]' AS vector(2)) <-> CAST('[0,2]' AS vector(2)) AS e, CAST('[1,2]' AS vector(2)) <#> CAST('[3,4]' AS vector(2)) AS d;

SELECT vector_norm(v) AS n2, (SELECT sum(abs(y)) FROM unnest(CAST(v AS real[])) AS norm_elements (y))::double precision AS n1, (SELECT max(abs(y)) FROM unnest(CAST(v AS real[])) AS norm_elements (y))::double precision AS ninf, l2_normalize(v) AS u2, CAST(ARRAY(SELECT x / (SELECT sum(abs(y)) FROM unnest(CAST(v AS real[])) AS norm_elements (y))::double precision FROM unnest(CAST(v AS real[])) WITH ORDINALITY AS e (x, i) ORDER BY i) AS vector) AS u1, vector_dims(v) AS dims, CAST('float32' AS text) AS base
FROM (SELECT CAST('[3, -4]' AS vector(2)) AS v) AS t;
