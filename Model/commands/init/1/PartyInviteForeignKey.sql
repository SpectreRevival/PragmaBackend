-- an invitation goes away with its party
DO $$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'party_invites_party_fk') THEN
		ALTER TABLE party_invites ADD CONSTRAINT party_invites_party_fk
			FOREIGN KEY (party_id) REFERENCES parties (party_id) ON DELETE CASCADE;
	END IF;
END
$$;
