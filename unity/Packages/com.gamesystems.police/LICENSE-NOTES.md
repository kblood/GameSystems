# com.gamesystems.police licence notes

- All code here is original and MIT, like the rest of GameSystems. It ports the rules and numbers of OpenCity's own MIT JS:
  `src/game/city/life.js` (updatePolice: dispatch pacing, retarget, arrival, officers out, siren unit),
  `src/systems/traffic/index.js` (dispatch window and approachLane), `src/game/city/crime-world.js` (PURSUIT),
  `src/systems/crime/response.js` (officer speed), `src/game/economy/model.js` (arrestEligible, bail) and
  `src/game/audio/sound/synthesis.js` / `city.js` (the siren tone, wail / yelp / hi-lo sweep and doppler).
- No assets. The siren and scanner sounds are synthesised at run time by the host from these numbers.
