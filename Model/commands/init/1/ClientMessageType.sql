-- message_type used to be text, and tables are only created if missing, so convert the column of an existing
-- database. A text that is not a label of the enum fails the conversion.
DO $$
BEGIN
	IF EXISTS (
		SELECT 1 FROM information_schema.columns
		WHERE table_schema = current_schema() AND table_name = 'client_messages'
			AND column_name = 'message_type' AND data_type = 'text'
	) THEN
		ALTER TABLE client_messages ALTER COLUMN message_type TYPE clientmessagetype
			USING message_type::clientmessagetype;
	END IF;
END
$$;
