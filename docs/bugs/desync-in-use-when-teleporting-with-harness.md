## Harness can get stuck on the client side it will remove the harness but on server and other peer side it looks like player is still attached to the harness


Possible solutions are to reset the in use for harness whenever it loads in and the player is the owner. Or check who the owner of the harness is. If there is no owner/the servr assume not in use.

Make players the source of ownership or make the server. and make server check if player is in radius of harness and if not remove them.

Also if owner interacts and it's in use then it must remove them. Maybe track their ZDOID for player who last used it and remove them that way too.