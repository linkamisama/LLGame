"""One-time flat-file import. No plaintext copy, no overwrite, no fish data."""
import os
import sys
import pwd
from pathlib import Path
import psycopg2

root = Path("/opt/LLGame")
fields = "name,female,face_id,hair_id,coat_id,pants_id,shoes_id,weapon_id,level,exp,hp,max_hp,mp,max_mp,str,dex,intelligence,luk,ap,job,fame,map_id,map_x,map_y"
schema = Path(__file__).with_name("schema.sql").read_text(encoding="utf8")
if sys.argv[1:] not in (["Check"], ["Cutover"]):
    raise SystemExit("invalid mode")
commit = sys.argv[1] == "Cutover"

def lines(filename):
    return [s for s in (root / filename).read_text(encoding="utf-8-sig").splitlines()
            if s and not s.startswith("#")]

def require(condition, label):
    if not condition:
        raise ValueError(label)

def migrate():
    accounts, wallets, characters, gear, releases = [], {}, [], [], []
    for s in lines("accounts.txt"):
        uid, username, salt, digest = s.split("|")
        accounts.append((int(uid), username, salt, digest))
        wallets[int(uid)] = 0
    require(accounts, "empty accounts file")
    seen = set()
    for s in lines("profiles.txt"):
        p = s.split("|")
        require(len(p) in (5, 6, 7), "unknown profile format")
        uid = int(p[0])
        require(uid in wallets and uid not in seen, "orphan or duplicate profile")
        seen.add(uid)
        wallets[uid] = int(p[1])
        # Deliberately ignore next fish instance, fishing dex and fish inventory.
        if len(p) >= 6 and p[5]:
            values = p[5].split(":")
            require(len(values) in (21, 24), "invalid character")
            if len(values) == 21:
                values.extend(["-1", "0", "0"])
            characters.append((uid, values[0], *map(int, values[1:])))
        if len(p) == 7 and p[6]:
            gear.extend((uid, int(item)) for item in p[6].split(","))
    if (root / "update.txt").exists():
        for line in lines("update.txt")[:1]:
            version, url, notes, forced = line.split("|")
            require(forced in ("0", "1", "true", "false"), "invalid release")
            releases.append((version,url,notes,forced in ("1","true")))

    user = pwd.getpwnam("postgres")
    os.setgroups([])
    os.setgid(user.pw_gid)
    os.setuid(user.pw_uid)
    conn = psycopg2.connect(host="/var/run/postgresql",dbname="llgame",user="postgres")
    cur = conn.cursor()
    cur.execute("SET LOCAL lock_timeout='2s'")
    cur.execute("SELECT pg_advisory_xact_lock(543209000)")
    cur.execute("SELECT to_regclass('public.schema_migrations')")
    require(cur.fetchone()[0] is None, "already initialized")
    cur.execute(schema)
    cur.executemany("INSERT INTO accounts(uid,username,salt_hex,hash_hex,created_at) VALUES(%s,%s,%s,%s,NULL)",accounts)
    cur.execute("SELECT setval('accounts_uid_seq',max(uid)) FROM accounts")
    cur.executemany("INSERT INTO wallets(uid,coins) VALUES(%s,%s)", list(wallets.items()))
    cur.executemany("INSERT INTO characters(uid,"+fields+") VALUES("+",".join(["%s"]*25)+")",characters)
    cur.executemany("INSERT INTO equipment_grants(uid,item_id) VALUES(%s,%s)",gear)
    cur.executemany("INSERT INTO client_releases(version,url,notes,forced) VALUES(%s,%s,%s,%s)",releases)
    cur.execute("SET LOCAL ROLE llgame")
    for cols, table, expected in [
        ("uid,username,salt_hex,hash_hex","accounts",accounts),
        ("uid,coins","wallets",list(wallets.items())),
        ("uid,"+fields,"characters",characters),
        ("uid,item_id","equipment_grants",gear),
        ("version,url,notes,forced","client_releases",releases)]:
        cur.execute("SELECT "+cols+" FROM "+table)
        require(sorted(cur.fetchall()) == sorted(expected),table+" mismatch")
        print("verified",table,len(expected))
    print("legacy profiles",len(seen),"verified")
    if commit:
        conn.commit()
        print("COMMITTED")
    else:
        # Exercise application permissions in the uncommitted schema; identity is rolled back with DDL.
        import secrets
        cur.execute("""WITH created AS (
            INSERT INTO accounts(username,salt_hex,hash_hex) VALUES(%s,%s,%s)
            ON CONFLICT(username) DO NOTHING RETURNING uid)
            INSERT INTO wallets(uid) SELECT uid FROM created RETURNING uid""",
            ("check_"+secrets.token_hex(6),secrets.token_hex(16),secrets.token_hex(32)))
        probe = cur.fetchone()[0]
        require(probe > max(wallets), "sequence mismatch")
        test_char = (probe,"Test",0,1,2,3,4,5,6,10,0,100,100,80,80,58,4,4,4,0,100,0,-1,0,0)
        cur.execute("INSERT INTO characters(uid,"+fields+") VALUES("+",".join(["%s"]*25)+") ON CONFLICT(uid) DO NOTHING RETURNING uid",test_char)
        require(cur.fetchone()[0] == probe, "character create")
        for expected in (1,0):
            cur.execute("UPDATE characters SET ("+fields+")=("+",".join(["%s"]*24)+"),revision=revision+1,updated_at=now() WHERE uid=%s AND revision=1 RETURNING uid",test_char[1:]+(probe,))
            require(cur.rowcount == expected, "revision guard")
        for expected in (2,0):
            cur.execute("INSERT INTO equipment_grants(uid,item_id) SELECT %s::bigint,unnest(string_to_array(%s,',')::integer[]) ON CONFLICT(uid,item_id) DO NOTHING",(probe,'1302000,1302001'))
            require(cur.rowcount == expected, "equipment deduplication")
        print("application role: registration, creation, revision guard, equipment deduplication OK")
        conn.rollback()
        print("DRY RUN rolled back")
    conn.close()

try:
    migrate()
except Exception as exc:
    # Do not send database DETAIL, credentials or player values to the console.
    print("Import stopped:", type(exc).__name__, getattr(exc,"pgcode",None),
          str(exc) if type(exc) is ValueError and "literal" not in str(exc) else "")
    sys.exit(1)
