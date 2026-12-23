-- division_type used to be an integer, and tables are only created if missing, so convert the column of an existing
-- database. The labels of the enum are in the order of those numbers. A number without a label fails the conversion.
DO $$
BEGIN
	IF EXISTS (
		SELECT 1 FROM information_schema.columns
		WHERE table_schema = current_schema() AND table_name = 'match_history_player_data'
			AND column_name = 'division_type' AND data_type = 'integer'
	) THEN
		ALTER TABLE match_history_player_data ALTER COLUMN division_type TYPE crewdivisiontype
			USING (enum_range(NULL::crewdivisiontype))[division_type + 1];
	END IF;
END
$$;
