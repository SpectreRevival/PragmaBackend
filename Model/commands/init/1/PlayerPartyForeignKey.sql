-- a membership goes away with its party
DO $$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'player_party_party_fk') THEN
		ALTER TABLE player_party ADD CONSTRAINT player_party_party_fk
			FOREIGN KEY (party_id) REFERENCES parties (party_id) ON DELETE CASCADE;
	END IF;
END
$$;
