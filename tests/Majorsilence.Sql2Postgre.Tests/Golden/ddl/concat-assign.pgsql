-- sql2pg: phase Tables

-- sql2pg:object Table public.note status=Converted
CREATE TABLE public.note (
    id integer NOT NULL,
    body varchar(100) NOT NULL
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object Procedure public.append_mark status=Converted
CREATE FUNCTION public.append_mark(id integer, s varchar(20))
RETURNS TABLE (marked text)
LANGUAGE plpgsql
VOLATILE
AS $$
#variable_conflict use_column
BEGIN
    append_mark.s := CAST(append_mark.s || '+' AS varchar(20));
    UPDATE public.note
    SET body = note.body || '!'
    WHERE id = append_mark.id;
    RETURN QUERY SELECT CAST(append_mark.s || body AS text) AS marked
        FROM public.note
        WHERE id = append_mark.id;
END;
$$;

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.note.note_pkey status=Converted
ALTER TABLE public.note ADD CONSTRAINT note_pkey PRIMARY KEY (id);
