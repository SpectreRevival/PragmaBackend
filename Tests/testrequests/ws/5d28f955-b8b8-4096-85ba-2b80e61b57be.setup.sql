-- The division that GetDivisionRulesV1Request asks for. A test is retried, so the row may exist already.
INSERT INTO divisions (division_id, division_name, division_type, rules)
VALUES ('076636a1-5206-4051-b288-ddfa7da1ef39', 'CHALLENGER Division', 'Challenger', ROW(8, 5, 60)::crewdivisionrules)
ON CONFLICT DO NOTHING;
