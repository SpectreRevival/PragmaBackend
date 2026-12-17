-- friend requests are not implemented yet, so make player 1 a friend of player 0 directly
UPDATE friends_list SET friends = ARRAY['$player1.id']::UUID [] WHERE player_id = '$player0.id';
