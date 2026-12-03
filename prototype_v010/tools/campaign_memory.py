"""Regional stolen memories, evaluated when people speak rather than at spawn.

By RetchERezzed. First-demon victory restores personal recollection. Practical
skills, written directions, recruiting and quest/service actions remain usable.
"""
from __future__ import annotations

import copy
import json
import re

from campaign_data import CANON, lore, outer_flag
from entity_authoring import branch, cond_flag, say
from seamless_world import CENTERS, DUNGEON_BIOMES, INNER_BIOMES, STYLES, TOWN_BIOMES

REALMS = lore()['realms']
HEROES = {h['job_id']: h for h in json.loads((CANON / 'HERO_ROSTER_CANONICAL.json').read_text(encoding='utf-8'))}
RESIDENT_LINES = {}
RESIDENT_NAME_LINES = {}
for _region, _houses in json.loads((CANON / 'SETTLEMENTS.json').read_text(encoding='utf-8')).items():
    for _index, _house in enumerate(_houses):
        for _person, _resident in enumerate(_house[2:]):
            RESIDENT_LINES[f'THS_Resident_{_region}_{_index}_{_person}'] = _resident[2]
            RESIDENT_NAME_LINES[_resident[0]] = _resident[2]
            if _index == 0 and _person == 0:
                RESIDENT_LINES[f'HS_TownHost_{_region}'] = _resident[2]
for _region, _houses in json.loads((CANON / 'SEAMLESS_SETTLEMENTS.json').read_text(encoding='utf-8')).items():
    for _index, _house in enumerate(_houses):
        for _person, _resident in enumerate(_house['residents']):
            RESIDENT_LINES[f'THS_ExpandedResident_{_region}_{_index}_{_person}'] = _resident['lines'][0]
            RESIDENT_NAME_LINES[_resident['name']] = _resident['lines'][0]
RESIDENT_LINES.update({
    'HS_CourtResident_0': 'I put a clean bowl beside the kettle for the next traveler.',
    'HS_CourtResident_1': 'I used to carry the packs. These straps still need mending.',
    'HS_CourtResident_2': 'I saved a place beside the bread board for someone.',
    'HS_CourtResident_3': 'I get to light the two lamps at the gate.',
    'THS_CourtNeighbor_0': 'I mend cloaks. This patch needs two more stitches.',
    'THS_CourtNeighbor_1': 'Granddad says the gate squeaks in B flat.',
    'THS_CourtNeighbor_3': 'The small shelf is ours. Adults can borrow a book.',
    'THS_CourtNeighbor_4': 'I build the shelves before I count the books.',
    'THS_CourtNeighbor_5': 'My windows face the road. The light is excellent.',
    'THS_CourtNeighbor_6': 'Clean hands, clean water. The washcloth is beside the basin.',
    'THS_CourtNeighbor_7': 'The soup tastes better with my onions, or somebody said so.',
    'THS_ConcordReunion': 'There is still tea in the pot beside the company table.',
})
BIOME_REGIONS = {biome: region for table in (TOWN_BIOMES, DUNGEON_BIOMES, INNER_BIOMES)
                 for region, biome in table.items()}
BIOME_REGIONS.update({style[5]: region for region, style in STYLES.items()})
# The opening towns shelter the Thornwake branch. Companions carry their own
# home memories with them to Gaia; moving house does not change their demon.
BIOME_REGIONS.update({183: 'Thornwake', 158: 'Thornwake', 186: 'Thornwake'})
COMPANION_FRAGMENTS = {
    'Kael': 'These tracks are fresh. I can follow them, but I cannot remember who taught me.',
    'Mira': 'The little beast trusts my hands. Its name... I cannot find its name.',
    'Orren': 'I know how to hear the roots. The voice that first showed me... gone.',
    'Seren': 'My feet remember the salute. The person across the practice yard is a blur.',
    'Tovan': 'Breathe, then strike. My body knows the movement. My first teacher is a blank.',
    'Elowen': 'I can still hold a spear. I cannot remember who used to mend the strap.',
    'Finn': 'I can pick that lock. The kitchen door I used to slip through... whose was it?',
    'Saela': 'I can read the trail. A tent is sketched in my old book, but I cannot place the person beside it.',
    'Vesper': 'The words of the spell remain. These notes mention a promise, but I cannot find the person it was for.',
    'Brann': 'Shield up. I can still stand beside you. I cannot remember our old watch song.',
    'Ren': 'I know the blade and the broom. I cannot remember who left the porch light on.',
    'Dara': 'I can keep the guard. The names on my old watch list have slipped away.',
    'Lysandra': 'The spell comes when I call. I cannot remember the ink on my first lesson.',
    'Auri': 'My guest still answers. I cannot remember when I first set out the extra chair.',
    'Ilyra': 'I can read the account. My own handwriting feels like someone I should remember.',
    'Selene': 'I can still tend the wounded. I cannot remember whose bowl I kept warm.',
    'Kerris': 'I know the quiet way through. I cannot remember the knock that meant home.',
    'Eira': 'My hands remember the stitch. The person who wore this scarf... wait.',
    'Zahra': 'I can still keep my footing. I cannot remember the dance we did at supper.',
    'Petra': 'I can mix a remedy safely. I cannot remember who gave me the little blue jar.',
    'Rill': 'I can still copy the movement. The first person who laughed at my act... who?',
    'Cato': 'I can mend the mechanism and keep the beat. I cannot remember our old chorus.',
    'Maris': 'I can heal. My hands know the prayer. I cannot remember the faces beside these beds.',
    'Nyx': 'I know how to move unseen. I cannot remember who used to see me coming anyway.',
}
# Former generic tails are retained only as regression-test negative vocabulary.
# No emitted voice uses them.
HESITATIONS = (
    'There was more. I had it a moment ago.',
    'No. That is where the memory stops.',
    'I know this mattered to someone. Who was it?',
    'Please give me a moment. The next part will not come.',
    'I can see the thing, but the day around it is missing.',
    'Was that yesterday? I cannot hold the days apart.',
    'The words were here when I woke. Now I lose them again.',
    'I keep starting there. I cannot remember how it ends.',
)
# These are physical objects represented with native NPC records, not residents.
ACTIVITY_OBJECTS = {
    ('Thornwake', 'Grove'), ('Thornwake', 'Grotto'), ('Glasswind', 'Ribbon'),
    ('Glasswind', 'Bridge'), ('Astravale', 'Archive'), ('Astravale', 'Basin'),
    ('Bellsunder', 'Pin'), ('Bellsunder', 'Bell'), ('Sunchasm', 'Cargo'),
    ('Duskwater', 'Wreck'), ('Duskwater', 'Marks'),
}
EXCLUDED_PREFIXES = ('THS_First_', 'THS_Inner_', 'THS_Threshold_', 'THS_Prologue', 'THS_Tutorial')
EXCLUDED_KEYS = {'THS_HeartBelow', 'THS_NanWelcome'}
MEMORY_INTACT_NPCS = frozenset({'HS_HeadquartersSteward'})
ACTIVITY_FRAGMENTS = {
    'Thornwake': 'I laid out the seed packets. The handwriting is mine, but I cannot remember writing it.',
    'Glasswind': 'This ribbon was on my wrist. I know the knot, but not who tied it for me.',
    'Astravale': 'I sharpened this pencil for someone. Their face will not come back to me.',
    'Bellsunder': 'The hammer handle fits my hand. Who showed me how to hold it? I cannot remember.',
    'Sunchasm': 'There is a little cup beside the tally book. I cannot remember whose cup it is.',
    'Emberfall': 'I folded a cloth for the lunch pail. Someone used to share it with me. Who?',
    'Gloamfen': 'I have a candle in my apron. I meant to light it for someone. I cannot find their name.',
    'Duskwater': 'I keep this piece of chalk dry. I cannot remember who gave me the little tin.',
}
SERVICE_PREFIXES = ('THS_Activity_', 'THS_SideQuest_', 'THS_ExtraSite_', 'THS_UniteTutor_',
                    'THS_Archive_', 'THS_GaiaUpgrade_', 'THS_QuintarStable_',
                    'THS_SeamlessHarbor_', 'THS_SeamlessOwl_', 'THS_StrongholdGuide_', 'THS_Return_')
SERVICE_KEYS = {'HS_HeadquartersSteward', 'HS_Ledger', 'HS_OriginGuide', 'HS_StartingTownGate',
                'HS_ClassTrainer', 'HS_AppearanceKeeper', 'THS_Armory', 'THS_ItemArchive',
                'THS_HeartDoor', 'THS_HeartReturn', 'THS_KeepersLedger'}
SERVICE_FRAGMENTS = {
    'HS_Ledger': 'The ledger has room for your name. Mine... I had better read it again.',
    'HS_OriginGuide': 'The ledger has room for your name. Mine... I had better read it again.',
    'HS_ClassTrainer': 'I know the drills. The face of my first pupil will not come back to me.',
    'HS_StartingTownGate': 'I know the roads on the sign. I cannot remember who walked them beside me.',
    'HS_AppearanceKeeper': 'I can still braid hair. I cannot remember who first taught me to tie the ribbon.',
    'THS_Armory': 'I know the weight of a sword. The old forge where I learned it is a blur.',
    'THS_ItemArchive': 'I tied a string around this card. Whose name was I trying to keep?',
    'THS_GaiaUpgrade_Weapons': 'I can still work the bellows. I cannot remember the tune I worked to.',
    'THS_GaiaUpgrade_Armor': 'My fingers know the rivets. I cannot remember the coat I first repaired.',
    'THS_GaiaUpgrade_Items': 'The tonic labels are clear. I cannot remember who gave me the blue bottle.',
    'THS_GaiaUpgrade_Inn': 'The beds are made. I cannot remember who taught me to fold the corners this way.',
    'THS_HeartDoor': 'I can read the gate orders. The person who handed them to me has no face in my memory.',
    'THS_HeartReturn': 'I keep a stool beside the stair. I cannot remember who used to sit with me.',
    'THS_KeepersLedger': 'I can read these names. I cannot remember the hand that first opened this ledger.',
}
SERVICE_ROLE_FRAGMENTS = (
    ('THS_Return_', 'My boots know the stair. I cannot remember my first journey down it.'),
    ('THS_StrongholdGuide_', 'I can follow the trail markers. I cannot remember who helped me cut them.'),
    ('THS_Archive_', 'I can sort the cards. The voice that used to read beside me is missing.'),
    ('THS_UniteTutor_', 'I can count the practice beat. I cannot remember my first partner in the yard.'),
    ('THS_QuintarStable_', 'I measure the feed correctly. I cannot remember who made this little scoop.'),
    ('THS_ExtraSite_', 'I keep the workbench tidy. I cannot remember who left the small parcel on it.'),
    ('THS_SeamlessHarbor_', 'My hands know the mooring knot. I cannot remember the name of my first boat.'),
    ('THS_SeamlessOwl_', 'I know when to lower the glove. I cannot remember who gave it to me.'),
)
REGIONAL_KEEPSAKES = dict(zip(CENTERS, ('a folded leaf', 'a strip of blue cloth', 'a brass pencil cap',
    'a little wooden clapper', 'a chipped cup', 'a bent spoon', 'a candle stub', 'a smooth white pebble')))

# Authored loss beats, not chopped-up restored dialogue. Concrete objects stay
# recognizable; the relationships, occasions and people attached to them do not.
CITIZEN_LOSS_VOICES = dict(line.split('|', 1) for line in '''
Origin Guide|A name belongs on this line. I keep turning the page to see whether mine is on the other side.
Trainer Bess|The drill is sound. But that worn place in the yard... was someone always standing there with me?
Gatekeeper Lio|Two cups in the gatehouse. I only need one. I cannot work out who the other was for.
Maren Vale|The bowl by the kettle is clean. I keep reaching for a second spoon, though no one has asked for one.
Olin|These straps fit my shoulders. The initials on the inside ought to tell me whose pack this is.
Nell Vale|There is a place worn smooth beside the bread board. I cannot make myself put anything on it.
Timo|I can light both lamps. I wish I knew why I keep looking down the road after the second one catches.
Armorer Dain|This dent fits my thumb exactly. I can mend the shield. I cannot say why I wanted to keep the dent.
Archive Keeper|Someone underlined this name in red. My hands shake when I try to turn the card over.
Crown Gate Warden|The orders are legible. The signature is not. Or perhaps I simply do not know it anymore.
Gatehouse Keeper|That stool is too small for me. I leave it beside the stair anyway. Moving it feels wrong.
East Archive Keeper|A pressed flower fell out of the ledger. There is no entry for it. I checked every column.
Concord Host|There are more cups than chairs. I counted again. I still feel as though somebody has been left out.
The Heartroot Labyrinth|I can follow these trail marks. The knife that cut the oldest one has my initials, apparently.
The Skyhook Citadel|The old handline has a knot I cannot undo. I can tie it perfectly. Who showed me?
The Hollow Orrery|A second set of measurements fills this notebook. I do not know whose hand was steadier than mine.
The Cathedral of Silence|There is a breath marked before the last note. I keep waiting for someone to take it.
The Palace of a Thousand Mirrors|One mirror has a cloth over it. I am afraid to lift it, and I cannot tell you why.
The Crownforge|This glove has been patched inside the palm. The stitches are familiar. The hand that made them is not.
The Clockless Sepulcher|The watch is stopped at supper time. I wind it, then find myself setting a place for someone.
The Drowned Observatory|A name is scratched beneath the tide mark. I trace the letters, but they will not become a person.
Tiller Mae|The seed tally is in my writing. Beside it I drew a little face. Was that a good harvest? I cannot tell.
Hobb|There is a boot print in the old road sketch, right beside mine. I cannot picture the person wearing it.
Marta|I tasted the soup and nearly called someone in to try it. The name went before I opened my mouth.
Perrin|The latch is loose. I think I left it for somebody. I stay awake listening, though I cannot say for whom.
Edda|Two seeds in each paper fold. I know one goes in the ground. The other... I must have had a reason.
Ivo|The axe handle is worn to my grip. I know how to swing it. I cannot remember the first tree I cut.
Fenn|There is a spare ration in my bag. I keep checking it, as though somebody smaller might need it.
Nell|An empty cocoon in a little box. I ought to know why I kept something that had already been left behind.
Cole|Three places stitched into this blanket. I cannot bring myself to unpick any of them.
Siv|The sluice turns easily. There is a mark beside it at the height of a child's hand. Whose hand?
Bram|I count the winch clicks. At the last one I expect a voice above me. Nothing comes.
Keeper Venn|The plain lenses are easy to sort. This chipped one has a ribbon around it. I keep putting it back in my pocket.
Tessa|I can see the crack in this lens. It is the day it broke that is missing.
Maren|The shutter has two catches. I close one, then stop. Someone had a reason for wanting the other open.
Rafe|The sky chart is clear enough. The little boat drawn in its corner means something to me. It must.
Archivist Sen|My name is in this old book. So is another, written close beside it. The space between them hurts to look at.
Una|I have crossed out half this page. The next line says to trust someone. I cannot read the name.
Aven|I moved that empty chair out of the draft. An empty chair. Why did I worry about it being cold?
Eli|I can measure the shadow. I cannot remember when I stopped liking the light from that window.
Dema|There are star marks on my worktable. One is circled twice. I wish I could ask the person who drew them.
Lark|This lens makes everything larger. I tried looking at a tiny face in a picture. It did not help.
Teacher Runa|The lesson is ready. I keep writing one pupil's name in the margin, then staring at it.
Nim|There is an extra star in this drawing. I think it was a joke between us. Between... who?
Bellkeeper Oda|I lift the supper bell and forget who I was going to call. The bell is heavier than it looks.
Caro|A hundred little bells, and one space on the shelf. I cannot find the one that ought to fill it.
Aunt Nessa|This scrap says 'no mint' in very small letters. I keep it by the soup, but I cannot place the person who wrote it.
Bel|I heard boots on the stairs and stood up before I knew why. I do not know what I expected to see.
Mikkel|There is straw in the bell. The note beside it is mine. What was I trying to keep quiet?
Hett|The iron came with a letter. I can read the order. The greeting sounds as if it was meant for somebody I knew.
Reeve Leda|My hand makes the opening beat. Then I wait for other hands, and I cannot picture any of them.
Jonas|Someone corrected this note in my exercise book. I want to ask them again. I do not know where to go.
Sister Vela|Fresh mint by the bed. I know it belongs there. There was another reason, beyond the smell.
Ansel|The cups tremble when the bell rings. I have arranged them this way before. Why does that frighten me?
Sable|The rope passes every test. There is a little knot near the end I cannot make myself cut away.
Waterkeeper Nessa|I can balance the scales. I cannot explain why I keep checking the smaller cup against my palm.
Hakim|I filled a spare flask without thinking. The strap is tied much too short for my shoulder.
Idra|The shaded bed is made for one. I keep folding back the blanket on the other side.
Sami|A face appeared in the basin. I wanted to be angry with it, but I could not be certain it wasn't mine.
Apothecary Lale|Both labels agree. This blue bottle still makes me hesitate. Somebody taught me to be careful with it.
Fara|The spare jars are empty. I keep hearing myself say 'take another' to a person I cannot see.
Rill's understudy, Fenna|I can finish the speech. It is the laugh after the last line I keep waiting for.
Yusef|This mask has no mouth. I cannot tell whether I made it that way on purpose.
Jale|The stakes are in a straight line. Two sets of footprints beside them, on this old survey. One must be mine.
Sohra|I count everyone before we move. I think I once got the number wrong. That is all I can reach.
Tala|The small bucket fits in two hands. I put it out at dawn and cannot remember who will lift it.
Rashad|There is a worn road in my drawing and a very bright one crossed out. I wish I knew whose journey this was.
Smith Garrick|The hammer sits well in my hand. There is a smaller hammer beside it. I cannot look at that one for long.
Ina|I know the color steel should be. I cannot remember whose voice first told me to watch for it.
Proprietor Roan|That table stays clear. I could use the space. I cannot make myself use the space.
Esme|I leave a towel by the door when it rains. Somebody used to come in soaked. Or that is what the towel suggests.
Corporal Deren|There is a question written beneath my orders. It is in my own hand. I cannot remember asking it.
Nori|I can sound the wagon signal. When I pause for the answer, my chest feels tight.
Ossa|The pail has buckled in the heat. I keep reaching for a second handle that isn't there.
Firth|I tightened the straps before coming here. There is an old repair on the back I cannot have made myself.
Brother Evin|I put out a broom beside the prayer mat. It looks absurd. Taking it away looks worse.
Miri|The candles have no names beneath them. I have tried to write some. Nothing stays long enough.
Tamsin|These bowls fused together. I think people laughed about it once. I cannot find the sound.
Berto|I brushed the boots, then the floor. Someone would have had something to say about that. I almost know what.
Captain Merrow|The tide chart is old. There is a thumbprint in the varnish that does not match mine. I keep testing it.
Neris|The travel supplies are by the door. I have set aside a pair of gloves without putting a price on them.
Innkeeper Del|The stew is on the high shelf. I can see the water mark below it. There should be a story between those two things.
Gull|I can see the late berth from this table. I keep looking up whenever somebody brings in flour.
Ora|The net is mended. One loop is blue instead of brown. I cannot remember whether that was a mistake or a promise.
Len|I keep a word written on the back of my hand. It must prove something. I do not know what.
Pilot Ysra|Two different lines on this chart meet at the same place. I wish I could put a face to the other handwriting.
Cal|This page has room for a last word. I have been staring at the empty line all morning.
Deacon Moss|Someone asked a question about the sea. I can see the question mark in the sand, but not their face.
Leah|There are names on these copies. I know how to make the letters. I do not know who is missing.
Rook|Three lanterns on this sketch. The fourth is crossed out so hard the paper tore. Why was I afraid of it?
Pike|The last berth is empty. I keep defending that empty space, though I cannot remember the argument.
Sister Sola|The practice mat is by the door. I shook it out and nearly called to someone to come and fetch it.
Wayfarer Fen|These straps have been tied for a journey. I can read the route note, but not remember walking it.
Reader Kyte|The vent chart has no changes for weeks. I cannot tell you what the wind sounded like before.
Pela|I started to return a salute to an empty yard. My arm was halfway up before I noticed.
Lamplighter Olwen|I reach for the lamp at dawn instead of putting it out. There is a reason I cannot get hold of.
Warden Cett|Mud on the old trail map. Two clean thumbprints at the edge. I cannot place the people who held it.
Cook Adra|The bowls are out. I keep adding one more after I have finished counting.
Mournkeeper Jori|I opened my mouth to tell a small story. All I could find was the chair somebody had mended.
Seed Steward Iona|The seed packets have careful little drawings on them. I ought to know who needed pictures instead of words.
Quartermaster Veya|This handline is measured and marked. One knot is much smaller than the others. I keep touching it.
Reader Halden|The pencil is sharpened at both ends. Somebody had a habit of doing that. I cannot put a name to it.
Bellwright Alis|The hammer handle fits my hand. The tiny practice bell beside it feels as though it belongs to someone else.
Tally Keeper Imra|A little cup beside the tally book. There is no entry for it. I have checked twice.
Foreman Sima|Two spaces on the shift board have been rubbed clean. I cannot tell whether they are absences or mistakes.
Shift Caller Iben|There are work orders inside this boot. It is a sensible dry place. Why does finding them make me sad?
Quench Keeper Elsi|This cloth is folded beside the lunch pail. I keep putting half the bread on it.
Lamp Tender Neve|A candle in my apron. I meant to light it for somebody. Their name is the part that will not come.
Crypt Lamplighter|The blue shade has been polished where two fingers hold it. Mine fit. That tells me so little.
Hettie at the Wake|The other chair has a patch on its arm. I almost called out to the person who sat there. Almost.
Tide Pilot Maren|I keep this chalk in a little tin. The lid has a boat scratched on it, and I cannot tell you whose.
Archive Registrar|I can sort the cards. The empty space at the reading desk bothers me more than any missing entry.
Thornwake Archive Keeper|A leaf lies flat between these pages. I do not know what season I was trying to keep.
Glasswind Archive Keeper|The route note is tied with blue thread. I cannot remember why I was so careful with an ordinary note.
Astravale Archive Keeper|Someone corrected my sums in the margin. I have left room for another correction, without knowing who to expect.
Bellsunder Archive Keeper|The music card is worn at one corner. I keep holding it there, as if another hand might take it.
Sunchasm Archive Keeper|There is sand in this envelope. No letter. I cannot bring myself to empty it out.
Emberfall Archive Keeper|A soot print covers the signature. I can clean the paper. I am afraid of what will still be missing afterward.
Gloamfen Archive Keeper|A page is folded at the word 'tomorrow.' I cannot remember what we were going to do.
Duskwater Archive Keeper|This card smells of salt. I have read the name so often that the letters no longer look like letters.
Accompanist Della|I can count the beat. I keep leaving a breath for a second voice I cannot remember.
Track Keeper Enna|Two lines of footprints are marked here. I know how to follow them. I cannot tell you who walked beside me.
Anchor Keeper Esrin|The handline is sound. This little frayed end tied around my wrist must have meant something beyond rope.
Quay Surveyor Vian|The bearing is written down. A second name has been scratched out. Was that to protect them, or to forget them?
Gate Mason Sef|Two handprints in the mortar. Mine is the larger. I have checked until my fingers hurt.
Night Reader Nym|The lamp is turned toward the second chair. I was alone when I lit it. I think I was alone.
Cistern Steward Senna|There are two names on this cup tally. I can count every cup. Neither name becomes a face.
Watch Captain Isen|The watch list is clear. I keep saying one name too softly to hear. I cannot say it any louder.
Vigil Keeper Neris|Two blankets, folded together. I know how to make the bed. I cannot remember whom we were keeping warm.
Caravan Director Samir|The cargo note has a thumbprint beside mine. I keep pressing my hand there, hoping the shape will help.
Nera, Quintar Keeper|The feed scoop has a child's tooth mark in its handle. I laughed when I noticed. Then I could not say why.
Brackenmeet Stable|The smallest saddle has a green patch. I keep checking the buckle on a saddle no one has asked for.
Bellstep Monastery Stable|There is a ribbon tied to the low rail. I can tend the birds. I cannot remember who tied that knot.
Luminrest Stable|A drawing of a Quintar is pinned above the feed bin. It has eight legs. I wish I knew who made me keep it.
Hymnfall Stable|I started humming while I measured the feed. The tune stopped at a place where somebody ought to answer.
Manywells Stable|The spare water cup is much too small for a Quintar. I fill it anyway, then stare at it.
Cinderhold Stable|The saddle strap has a careful little repair. I could make the same stitches. I could not tell you who made these.
Stillhour Stable|The blanket on that rail is too short to cover a mount. I do not know why I brought it here.
Mirelight Quay Stable|There is a shell tied to the bridle. I do not remember the shore it came from, or who gave it to me.
Tess|The fish on that vane looks pleased with itself. I think somebody asked me to make it smile. Who asks a thing like that?
Hale|These rivets are evenly spaced. I keep making room for a smaller hand at the edge of the bench.
Linden|The blue bottle has no label. I can test what is in it. That will not tell me why I kept the bottle.
Anwen|I folded the corners neatly. I nearly called someone to come and see, as though I had only just learned.
Stylist Elin|I can tie this ribbon without looking. I cannot picture the first head I tied it around.
Reedworker Dessa|The willow is soaking. There are two bowls set for breakfast. I do not know whether I should put one away.
Ollie|This tiny basket is empty. I think I was making a house for something. It must have fitted once.
Grandfather Peren|The chair faces the sun. I tried turning it around and felt as though I had broken a promise.
Lissa|There is an old water stain over that chair. I can mend the roof. I cannot remember who used to sit beneath it.
Teacher Varda|The acorns make good counters. One has a face drawn on it. I cannot bring myself to use that one.
Nella Birch|This leaf has my name on it. Someone must have helped me with the last letter. It is much better than the others.
Pathkeeper Odrik|The dry boards are stacked correctly. There is a tiny boot nailed over the shelf. Why would I put that there?
Mapkeeper Heska|A doorstone is marked in this notebook. The argument beside it is crossed out. I cannot remember whose side I was on.
Host Dov|The kettle rattles. I nearly answered it with a joke. There was somebody who would have understood.
Mina|Stones in the napkin basket. I know they keep the cloth down. I cannot remember who kept laughing at them.
Seamster Ulen|The sleeve is pinned ready. I know the measurements, but I cannot call up the person who wore it.
Hara|Curtains on one page, shutters on the other. I must have been arguing with somebody. The handwriting is not mine.
Storekeeper Bessa|The sacks belong on the slats. This flour handprint on the wall is so small. Why did nobody wipe it away?
Tully|I have made holes in this little box. I think something lived in it. I cannot remember what I called it.
Orsa|Three cups. I can count them. I cannot understand why putting one away feels so unkind.
Helvi|There is a long story written in this book. My name is beside a much shorter one. I cannot remember either ending.
Medic Avrel|The bandage is tied well. I keep checking a little sling hanging beside it, though there is no patient in it.
Senn|There is a shelf bracket in my pocket. I can fix it. I cannot remember whose room it belongs in.
Surveyor Neme|Two routes on the flour map. Somebody has drawn a roll in the margin instead of signing it. That should tell me who.
Pax|My hand goes to the low rail before I look. I cannot remember what I was afraid might fall.
Fenna Reed|The weather vane is a fish. I can explain the bearings. I cannot explain the fish.
Keeper Miren|This quiet bench has two cushions. I keep smoothing the empty one as though somebody might be uncomfortable.
Brother Osric|I sweep toward the door. There is an old arrow the other way on the broom. I wish I knew who drew it.
Weather Clerk Junia|The rain totals are in order. A little cloud drawn beside my name makes me want to laugh and cry at once.
Taben|The rain jar has my name on it. Underlined. I suppose I once needed reminding, but the day is gone.
Printer Ressa|Ink on both elbows again. I looked up to see whether somebody had noticed. I cannot remember whom I hoped to catch smiling.
Yorin|The poem is in tiny type. The note beside it says 'less paper.' I ought to know whether that was a joke.
Baker Som|The rolls are shaped like suns. I can bake them in the dark. I cannot remember who asked for the first batch.
Vivi|The raisins tell me which buns are moons. I keep hiding one in my pocket. Was I saving it for somebody?
Polisher Edra|The clean cloth is ready. These spectacles are not mine. I cannot remember the face behind them.
Clem|Two blue trays, and a stern note about colors. I think I did something foolish. I wish I could remember just the foolish part.
Tutor Relda|The practice bell is too large for these small gloves. I can see that. I cannot remember the child they were made for.
Perlo|I can play the lunch call. I keep stopping before the note that would bring somebody running.
Miller Voss|I think I had a daughter. Or a son? These little handprints in the flour... I cannot work out which.
Amma|The grain tally includes a complaint about the rain. It is underlined twice. I ought to know whose joke that was.
Lotte|A blue apron and a blue blanket. I cannot remember whether I was pleased with the color or furious about it.
Dyer Renn|The dye is measured correctly. There is a clean patch in the shape of a cat on that blanket. I have no explanation.
Keeper Morna|The tallies are written low on the wall. I crouch to read them and nearly call somebody over to check my count.
Ellet|There is a coat among the grain sacks. I counted it before I noticed. Its pockets are full of things I ought to know.
Cook Nasrin|Two lunches on the cool shelf. I cannot remember whether I have made too much or somebody is late.
Isham|The jar handles are sound. I keep glancing toward the kitchen as though someone might be watching me carry them.
Matmaker Umi|The weave lets the hot air through. I cannot remember who used to sit with me on the finished mats.
Dalia|The little mat fits my doll. I started to give her a voice, and could not remember whose voice it should sound like.
Grandmother Suri|The window is low enough to sit at. I keep turning toward footsteps and failing to find the name.
Kerin|These sandals are much too large. I think wearing them was supposed to make somebody laugh.
Potter Emina|A narrow neck for water, a wide one for biscuits. This tiny jar is neither. I cannot remember who it was for.
Hadril|My foot keeps the wheel steady. There is an argument scratched into the stool about going too fast. I wish the voice would come with it.
Pay Clerk Teren|The pencil is sharp. There is a little drawing inside the pay book. I can account for every coin and not for that.
Willa|One sharpened pencil ought to be enough. I nearly teased someone about the whole row beside it. The name is gone.
Washer Huld|The soot will wash out. This coat has a patch I keep touching. I cannot remember the person who wore it thin.
Cobbler Teva|The sole needs work. I know that at a glance. Why do I keep looking at the little boot on the shelf instead?
Dinn|Two different laces in my boots. I must have had a reason. I cannot tell you whether it was a good one.
Marva|The bread tin has a note inside: 'eat something.' I cannot put a face to the handwriting.
Alva|I wrote 'you too' under a note in the bread tin. I cannot remember who needed to hear it.
Host Venn|The boots go on the rack. A little pair has been left beneath it. I keep making room around them.
Runi|This sheet has been mended so often the patches touch. I cannot remember why I chose to keep this one.
Weaver Pel|The reed seat flexes as it should. Someone has worn a little groove in the arm with a ring. Whose ring?
Asha|The weaving curls into a bowl. I can make it flat if I try. I cannot remember why I liked it crooked.
Stallkeeper Iven|The high shelf is dry. There is an empty place there I keep dusting more carefully than the rest.
Sera|Mud on my boots, a turnip in my pocket. That sounds like the end of a joke. I cannot find the beginning.
Merrit|There is a lemon-cake recipe tucked into this invitation. I know it matters. I cannot remember whose day it is.
Pip|Eight candles in the drawing. Somebody told me to stop there. I cannot remember whether they were laughing.
Herbalist Otta|The herbs are dry. Three hats hang beneath the doorway bunch. I cannot put a person under any of them.
Lorren|I have written the labels very large. I know someone needed that. I cannot remember whose eyes I was helping.
Boatwright Ceri|The pole is the right length. A wet stocking is tied around it. I ought to know whose joke that was.
Teacher Hessa|The daylight lesson is written out. The story for lamplight is just a blank page. I keep waiting for the first sentence.
Nima|There is a frog beside these sums. The numbers get smaller along the page. I think it was supposed to be funny.
Tea Maker Fennel|The kettle fills four cups. I keep reaching for a fifth, then wondering whose place I have forgotten.
Orin Moss|These reed biscuits are awfully firm. Somebody had a polite word for them. I almost have it.
Postkeeper Sella|The address is clear. There is a paw print across the envelope. I cannot remember the name I used to scold.
Sailmaker Veda|The needle has a palm guard. I know not to lend one without the other. Who made me learn that so carefully?
Otis|The sail covers the floor. I felt like asking if we could sleep under it. I cannot remember who 'we' would be.
Tolla|Salt on the wall again. There are two paintbrushes in the jar, but only one of them fits my hand.
Hew|The ladder is steady. I cannot remember why a paintbrush has been tied to it with a note saying 'no.'
Fish Smoker Ada|The fish is done. This coat smells of smoke too. Someone would have laughed at me for that. I think so.
Enna|Three knots in the fish bundle, then another. I cannot remember whom I was trying to keep out.
Ressa|Two stitches left in this cloak. I know how to finish it. I cannot remember who will come for it.
Pell|The gate squeaks on one note. I nearly ran inside to tell somebody I had heard it again.
Beren|This key fits that door, perhaps. I cannot remember turning it, or who would be waiting on the other side.
Corin|The shelf is level. A smaller pencil line runs beside mine on the plans. I wish I knew whose it was.
Edda Moss|My window faces the road. I keep looking out before I can remember what I am looking for.
Brenna|The washcloth is folded beside the basin. I put my hand out for another hand, and there was no one there.
Cobb|These onions must go in the soup. I nearly claimed somebody taught me that. I cannot find the somebody.
Keeper Orla|The sill has a planting calendar scratched into it. I trace one little mark more often than the rest. I cannot say why.
Signalman Peto|Four lamps on this old sketch. I keep reaching to light the last one, as though someone were still on the road.
Surveyor Lune|One wheel has no label. I think that used to amuse us. I cannot picture who stood here with me.
Bellwright Tessa|Names inside the practice bell. I can read them aloud. None brings back the hand that held the hammer.
Caretaker Hami|Every old jar has a family mark. I have been searching for mine, though I cannot remember what it looked like.
Quarryman Osric|The stone was cut around an old track. I know how to follow it. I cannot remember who I was meant to meet at the end.
Sister Velde|The names are safe upstairs. I can read every line. I cannot find the voices that belong to them.
Wreckkeeper Ansa|Storms below this mark, boats above it. I keep touching one little notch as though it could answer me.
Mirelight West Pier Harbormaster|The mooring knot holds. This little shell is tied into it. I cannot remember the child who might have put it there.
Cinder Coast Landing Harbormaster|The berth list is current. There is an old name beneath the varnish I keep trying to read.
Courtyard Keeper|The lamps are trimmed. I keep turning at the sound of my own steps, expecting another set behind me.
'''.strip().splitlines())

# Repeated role names are separate people, and the workshop Tess is not the
# resident who made the fish-shaped weather vane.
KEY_LOSS_VOICES = {
    'THS_Resident_Thornwake_3_0': 'The trail marks are cut deeply enough for rain. I keep adding another, as though somebody still needs help coming home.',
    'THS_Resident_Bellsunder_5_1': 'Two coats on one peg. I keep counting them twice, then looking at the spoons. I cannot explain the spoons.',
    'THS_CourtNeighbor_3': 'The little shelf has my books on it. There is a much larger bookmark in one. I cannot remember who was reading beside me.',
    'THS_Return_0': 'There is a leaf pressed into the stair map. I cannot remember the walk that brought it here.',
    'THS_Return_1': 'The stair rope has a blue thread through it. I cannot remember whose sleeve lost the thread.',
    'THS_Return_2': 'A tiny boat is scratched on the bottom step. I keep looking down at it before I leave.',
    'THS_Return_3': 'The landing smells of cooling iron. I almost know what kitchen that reminds me of.',
    'THS_Return_4': 'A star is penciled beside the stair count. I cannot remember whom I was going to show it to.',
    'THS_Return_5': 'There is a wax mark on the handrail. I cannot find the night when somebody waited there.',
    'THS_Return_6': 'The stair sketch includes a little cup. I cannot remember why water mattered on that journey.',
    'THS_Return_7': 'A broken bell string marks this page. I keep expecting to hear a voice when I touch it.',
    'THS_SeamlessOwl_0': 'The glove fits. The little scar beside my thumb must have a story. I cannot find it.',
    'THS_SeamlessOwl_1': 'A feather is tucked behind the feed note. I cannot remember whose name I gave the bird.',
    'THS_GaiaUpgrade_Weapons': 'I can work the bellows. The tune I was supposed to work to has gone completely quiet.',
    'HS_OriginGuide': 'The first page has a place for a name. I keep checking whether somebody has already written mine.',
}


def has_authored_loss_voice(row):
    return row['NpcData'].get('Key') in KEY_LOSS_VOICES or _name(row) in CITIZEN_LOSS_VOICES


def _keeps_contextual_speech(row):
    """Quest/service clues are authored context, never keyword-filtered.

    Menus, rewards and service actions also identify residents carrying optional
    work, even when that work was merged under an ordinary household NPC key.
    Their existing quest-state branches still decide which clues are current.
    """
    npc = row['NpcData']; key = npc.get('Key') or ''
    return (key.startswith(SERVICE_PREFIXES) or key in SERVICE_KEYS or
            any(n.get('ActionType') in (5, 8, 14, 15, 26, 27, 48) for n in _walk(npc['Pages'])))


def first_demon_flag(region):
    """The authoritative regional outer victory, independent of inner seals."""
    return outer_flag(REALMS[region])


def region_for_entity(row, world):
    """Resolve authored home, regional biome, then actual world territory."""
    npc = row.get('NpcData') or {}
    key = npc.get('Key') or ''
    if key.startswith(('HS_Hero_', 'HS_GaiaCompanion_')):
        return HEROES[int(key.rsplit('_', 1)[1])]['realm']
    for region in REALMS:
        if region in key.split('_'):
            return region
    if key.startswith(('HS_CourtResident_', 'THS_CourtNeighbor_', 'THS_GaiaUpgrade_')) or key in {
            'HS_HeadquartersSteward', 'HS_OriginGuide', 'HS_Ledger', 'HS_StartingTownGate',
            'HS_ClassTrainer', 'HS_AppearanceKeeper'}:
        return 'Thornwake'
    if row.get('BiomeID') in BIOME_REGIONS:
        return BIOME_REGIONS[row['BiomeID']]
    point = row['Coord']
    x, z = (max(0, min(world.size - 1, int(point[axis]))) for axis in ('X', 'Z'))
    return world.region_at(x, z)


def _walk(value):
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from _walk(child)
    elif isinstance(value, list):
        for child in value:
            yield from _walk(child)


def _exception(row):
    npc = row.get('NpcData') or {}; key = npc.get('Key') or ''
    if row.get('EntityType') != 0 or not npc:
        return 'not a speaking person'
    if key in MEMORY_INTACT_NPCS:
        return 'Nan alone has always remembered'
    if key in EXCLUDED_KEYS or key.startswith(EXCLUDED_PREFIXES):
        return 'enemy, seal mechanism, or authored cinematic/tutorial'
    textures = [outfit.get('TextureKey') or '' for outfit in npc.get('Outfits', [])]
    if not any(t.startswith('Actor/') for t in textures):
        return 'invisible event or physical mechanism'
    if any('/Animal_' in t for t in textures):
        return 'animal companion'
    if key.startswith('THS_Activity_'):
        pieces = key.removeprefix('THS_Activity_').split('_', 1)
        if tuple(pieces) in ACTIVITY_OBJECTS:
            return 'activity object with an NPC-shaped interaction record'
    if key.startswith('THS_SideQuest_') and not key.endswith('_giver'):
        return 'quest site object'
    if not any(n.get('ActionType') in (1, 14) for n in _walk(npc.get('Pages', []))):
        return 'no spoken interaction'
    return None


def _name(row):
    return row['NpcData']['Outfits'][0]['Name'].split(' (', 1)[0]


def _fragment(row):
    name = _name(row); key = row['NpcData']['Key'] or ''
    if name in COMPANION_FRAGMENTS:
        return name + ': ' + COMPANION_FRAGMENTS[name]
    if key in KEY_LOSS_VOICES:
        return name + ': ' + KEY_LOSS_VOICES[key]
    if name in CITIZEN_LOSS_VOICES:
        return name + ': ' + CITIZEN_LOSS_VOICES[name]
    # Unknown future actors cannot silently inherit another citizen's voice.
    raise ValueError('Author a personal memory-loss line for ' + key + ' / ' + name)


def _personal_claim(text):
    """Identify personal history, including ordinary banter on service pages.

    This never decides whether a quest clue is retained. Contextual clues are
    always kept; only their source changes from recollection to a current record.
    """
    return bool(re.search(
        r"\b(?:I|we) (?:remember|recall|used to|once|learned|taught|was|were|had|met|"
        r"asked|promised|made|sent|gave|brought|left|kept|wrote|grew|came|told|found|"
        r"sat|went|lost|saw|heard|put|tried|helped|watched|carried|worked|lived)\b|"
        r"\b(?:mother|father|sister|brother|daughter|son|children|dad|mum|granddad|grandmother|grandfather|aunt|uncle)\b|"
        r"\b(?:I|we)(?:'ve| have|'d| had)\b|\bused to\b|\bremember(?:s|ed)?\b|"
        r"\b(?:taught|showed|asked|promised|left|brought|told|gave|sent|invited)\b[^.!?]*\b(?:me|my|us)\b|"
        r"\b(?:yesterday|last winter|last year|years ago|for thirty years|for years)\b",
        text, re.I))


def _preclear_speech(text):
    if not _personal_claim(text):
        return text
    # A written witness is usable even when its reader cannot recall the event.
    # Keep the complete authored directions and objective facts inside the record.
    evidence = re.sub(r'\bI remember\b', 'The account describes', text, flags=re.I)
    evidence = re.sub(r'\bwe remember\b', 'The account describes', evidence, flags=re.I)
    return 'The working record says: "' + evidence + '" I cannot place the day myself.'


def _guidance(text):
    """Practical clues and objective facts survive as learned/written knowledge."""
    return bool(re.search(r'\b(road|trail|path|stairs?|gate|threshold|follow|north|south|east|west|'
                          r'bring|return|collect|deliver|find|look for|recruit|speak|talk|visit|'
                          r'put|call|sound|read|check|take|start|low|high|middle|'
                          r'need|requires?|cost|gold|tonics?|supplies|heal|save|safe|'
                          r'guardian|archdemon|star-seal|seal|chart|map|marked|'
                          r'battle|fight|defeat|press|choose|equip|ability|job|class|'
                          r'fill up|three|eight)\b', text, re.I))


def apply_memory_restoration(mod, world):
    """Rewrite only speech; retain page conditions and all gameplay actions.

    Every branch is Condition/Flag inside the existing interaction. No second
    cached NPC page, global 'any demon', or replacement quest flag is involved.
    Returns explicit source coverage for packaging/QA reports.
    """
    report = {'affected_npcs': 0, 'speech_actions': 0, 'regions': {}, 'npc_regions': {}, 'excluded_npcs': {}}
    for row in mod['Entities']:
        npc = row.get('NpcData')
        if not npc:
            continue
        key = npc.get('Key') or str(row['ID'])
        reason = _exception(row)
        if reason:
            report['excluded_npcs'][key] = reason
            continue
        if 'Memory restoration:' in row.get('Comments', ''):
            raise ValueError('Memory restoration already applied to ' + key)
        # The ordinary elder shares the opening's human-scale loss, with no new
        # geometry or recruitment/quest identity change.
        if key == 'THS_CourtNeighbor_2':
            for outfit in npc['Outfits']:
                outfit['Name'] = 'Beren'
            for node in _walk(npc['Pages']):
                if node.get('ActionType') == 1:
                    node['Data']['Message'] = 'Beren: My own front door. I remember painting it with my daughter. Come in if you need to sit; I can put the kettle on.'
        region = region_for_entity(row, world)
        fragment = _fragment(row)
        flag = first_demon_flag(region)
        contextual = _keeps_contextual_speech(row)

        def rewrite(actions):
            result = []
            for step in actions:
                kind = step.get('ActionType'); data = step.get('Data') or {}
                if kind == 3:
                    data['ConditionActionsTrue'] = rewrite(data['ConditionActionsTrue'])
                    data['ConditionActionsFalse'] = rewrite(data['ConditionActionsFalse'])
                    result.append(step)
                elif kind == 1:
                    text = data['Message']
                    # The broken personal recollection is spoken once at the
                    # opening of the interaction. Only useful facts follow it;
                    # old everyday banter waits for actual local restoration.
                    retain = contextual or (_guidance(text) and not _personal_claim(text))
                    if retain:
                        spoken = copy.deepcopy(step)
                        spoken['Data']['Message'] = _preclear_speech(text)
                        lost = [spoken]
                    else:
                        lost = []
                    result.append(branch(cond_flag(flag), [step], lost))
                    report['speech_actions'] += 1
                else:
                    # Menu labels, costs, branch keys and every gameplay action
                    # remain exactly authored, including pre-clear turn-ins.
                    result.append(step)
            return result

        for page in npc['Pages']:
            if page.get('TriggerType') != 0:
                continue
            page['Actions'] = rewrite(page['Actions'])
            # Service-only pages still show memory loss before their functional
            # menus. Restored people speak in their original authored voice.
            intro = branch(cond_flag(flag), [], [say(fragment)])
            insert = 1 if page['Actions'] and page['Actions'][0].get('ActionType') == 0 else 0
            page['Actions'].insert(insert, intro)
        row['Comments'] = row.get('Comments', '') + ' Memory restoration: ' + region + ' / ' + flag
        report['affected_npcs'] += 1
        report['npc_regions'][key] = region
        report['regions'][region] = report['regions'].get(region, 0) + 1
    return report
