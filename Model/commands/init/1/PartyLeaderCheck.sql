-- The generator cannot write this check: it is a function over the members of a party.
CREATE OR REPLACE FUNCTION at_least_one_member_leader(arr PARTYMEMBER [])
RETURNS BOOLEAN AS $$
	SELECT EXISTS (
		SELECT 1
		FROM unnest(arr) AS unpacked_member
		WHERE unpacked_member.is_leader IS TRUE
	);
$$ LANGUAGE sql IMMUTABLE;

DO $$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'at_least_one_leader') THEN
		ALTER TABLE parties ADD CONSTRAINT at_least_one_leader CHECK (
			at_least_one_member_leader(members)
		);
	END IF;
END
$$;
