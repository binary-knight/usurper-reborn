# Usurper Reborn v1.3.23

## Changelist

### Saves and new games

• Fixed new single-player games that could start without the classic townspeople, their teams and a king (#304)
• Fixed a hero's save list holding the saves of another hero whose name begins the same
• Fixed the last save after a time-out or a lost connection on BBS doors

### Packs and shops

• Fixed ways the pack could go over 50 items through gifts, shops, storage, auctions and trades (#301)
• Improved the Healer, which shows the most health your gold covers, tax included (#301)

### Online and BBS

• Fixed the server not saving the players online when it is stopped by systemd or Docker
• Improved how the server handles many logins at once, and a login left waiting is closed after a while
• Fixed the update script failing while the server was running
