// Local PostgreSQL simulation. No HTTP client or Supabase credentials required.
// npm install --prefix build/dbtest --ignore-scripts @electric-sql/pglite@0.6.1
// node Cloud/rooms-test.mjs
import { PGlite } from '../build/dbtest/node_modules/@electric-sql/pglite/dist/index.js';
import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';

const sql = file => readFileSync(new URL(file, import.meta.url), 'utf8');
const fixture = sql('fixtures/meter-2.1.5.sql');
const upgrade = sql('upgrade-rooms.sql');
const current = sql('meter.sql');
const db = new PGlite();
const query = async (text, args = []) => (await db.query(text, args)).rows;
const scalar = async (text, args) => Object.values((await query(text, args))[0])[0];
const rpc = () => scalar("select prosrc from pg_proc where oid='public.meter_action(text,jsonb)'::regprocedure");
const setup = `
  create role anon;
  create role authenticated;
  create schema auth;
  create table auth.users(id uuid primary key);
  create function auth.uid() returns uuid language sql as $$
    select nullif(current_setting('test.uid',true),'')::uuid
  $$;
  create schema realtime;
  create table realtime.messages(topic text, extension text, payload jsonb, event text, private boolean);
  create function realtime.topic() returns text language sql as $$ select current_setting('test.topic') $$;
  create function realtime.send(jsonb,text,text,boolean) returns void language sql as $$
    insert into realtime.messages values ($3,'broadcast',$1,$2,$4)
  $$;
`;
async function action(user, op, args, legacy = false) {
  await query("select set_config('test.uid',$1,false)", [user]);
  await db.exec('set role authenticated');
  try {
    return await scalar('select public.meter_action($1,$2)', [op, JSON.stringify(legacy ? args : {rooms:'1', ...args})]);
  } finally { await db.exec('reset role'); }
}
const old = (user, op, args = {}) => action(user, op, args, true);
async function ok(user, op, args = {}) {
  const result = await action(user, op, args);
  assert.ok(result && !result.error, op + ' rejected: ' + result?.error);
  return result;
}
async function reject(user, op, args, error) {
  assert.deepEqual(await action(user, op, args), {error}, op + ' should return only ' + error);
}
const read = (u, args) => ok(u, 'read', args);
const ids = snapshot => snapshot.members.map(m => m.id).sort();
const find = (snapshot, room) => snapshot.rooms.find(r => r.id === room);
const enter = (user, room, code, name) => ok(user, 'joinRoom', {name, room, code});
const preview = (user, code) => ok(user, 'previewRoom', {code});
async function make(owner, name, roomName) {
  const created = await ok(owner, 'createRoom', {name, roomName});
  const room = find(created, created.createdRoom);
  assert.ok(room);
  assert.equal(room.name, roomName);
  assert.equal(room.owner, owner);
  assert.deepEqual(room.ids, [owner]);
  assert.equal(room.allowInvites, true);
  assert.match(room.code, /^[A-F0-9]{8}$/);
  assert.ok(Math.abs(room.expiresAt - Date.now()/1000 - 1800) < 5);
  return room;
}
const renew = async (user, room) => find(await ok(user, 'roomInvite', {room}), room).code;
const clear = () => db.exec('truncate realtime.messages');
async function notifications(targets, peer = null) {
  const messages = await query('select * from realtime.messages');
  assert.deepEqual(messages.map(m => m.topic).sort(), targets.map(id => 'meter:' + id).sort());
  for (const m of messages) {
    assert.equal(m.event, 'changed');
    assert.equal(m.private, true);
    assert.equal(m.extension, 'broadcast');
    assert.deepEqual(m.payload, peer ? {peer} : {});
  }
}
async function checkGrants() {
  await db.exec('set role anon');
  await assert.rejects(() => scalar("select public.meter_action('read')"), /permission denied/i);
  await db.exec('set role authenticated');
  for (const table of ['people','pairs','rooms','room_members','room_checks']) {
    await assert.rejects(() => query('select * from meter_private.' + table), /permission denied/i);
  }
  await db.exec('reset role');
  await assert.rejects(() => read(''), /unauthorized/i);
}

try {
  await db.exec(setup);
  await db.exec(fixture);
  // The deployment guard must abort atomically when a different backend is installed.
  await db.exec(fixture.replace('case op', '-- different upstream version\n  case op'));
  await assert.rejects(() => db.exec(upgrade), /Unexpected meter_action version/);
  await db.exec('rollback');
  assert.equal(await scalar("select to_regclass('meter_private.rooms')"),null);
  await db.exec(fixture);
  const [a,b,c,d,friend,legacyPeer,outsider,limited,host,...guests] = Array.from({length:19}, () => randomUUID());
  for (const id of [a,b,c,d,friend,legacyPeer,outsider,limited,host,...guests]) {
    await query('insert into auth.users values ($1)', [id]);
  }
  const day = await scalar("select to_char((now() at time zone 'Asia/Seoul') - interval '5 hours','YYYY-MM-DD')");
  const study = {day, minutes:'71', weekMinutes:'559', tierUnits:'36000000', studying:'true', runMinutes:'14', sync:'2'};
  // Two independent legacy connections should never turn into a three-person room.
  for (const member of [b,friend]) {
    const {code} = await old(a, 'invite', {name:'A'});
    assert.equal((await old(member, 'join', {name:member===b?'B':'F', code})).members.length, 1);
  }
  const pair = await old(friend, 'invite', {name:'F'});
  assert.deepEqual(ids(await old(legacyPeer, 'join', {name:'L',code:pair.code})), [friend]);
  const oldToken = (await old(a, 'invite', {name:'A'})).code;
  await old(a, 'share', study);
  const original = await old(b, 'read');
  await db.exec(upgrade);
  await db.exec(upgrade);
  await checkGrants();
  assert.deepEqual(await old(b, 'read'), original);
  await clear();
  const before = await read(a);
  assert.equal(before.me, a);
  assert.deepEqual(before.rooms, []);
  assert.deepEqual(before.direct, []);
  assert.deepEqual(ids(before), []);
  assert.equal(before.sharing,false);
  assert.equal(before.code ?? null,null);
  await notifications([b,friend]);
  await clear();
  await read(a);
  await notifications([]);
  assert.deepEqual(ids(await old(b, 'read')), []);
  assert.deepEqual(ids(await old(friend, 'read')), [legacyPeer]);
  assert.deepEqual(ids(await old(legacyPeer, 'read')), [friend]);
  assert.equal((await old(outsider, 'join', {name:'Visitor',code:oldToken})).error,'code');
  assert.equal((await old(a, 'invite', {name:'A'})).error,'disabled');
  assert.equal((await old(a, 'share', study)).error,'disabled');
  for (const op of ['invite','join','remove']) await reject(a,op,{name:'A',id:b},'invalid');
  await old(b,'remove',{id:a});
  assert.equal(await scalar('select count(*)::int from meter_private.pairs'),3);
  assert.deepEqual(ids(await read(b)), []);
  assert.deepEqual(ids(await read(b, {peer:friend})), []);
  assert.deepEqual(ids(await read(outsider)), []);
  console.log('PASS Idempotent migration, grants, bidirectional legacy isolation, inactive pairs retained');

  for (const roomName of ['', '  ', 'a'.repeat(25), 'a\nb']) {
    await reject(a, 'createRoom', {name:'A', roomName}, 'roomName');
  }
  await reject(a, 'createRoom', {name:'', roomName:'스터디'}, 'name');
  const first = await make(a, 'A', '아침 스터디');
  const room = first.id;
  const {code} = first;
  // A preview never exposes IDs of individual members, their activity or tokens.
  assert.deepEqual(await preview(c, code), {id:room, name:first.name, ownerName:'A', count:1});
  assert.equal(ids(await read(c)).length, 0);
  await reject(c, 'joinRoom', {code, room:randomUUID(), name:'C'}, 'code');
  await reject(a, 'leaveRoom', {room}, 'owner');
  await reject(a, 'roomRemove', {room, id:a}, 'owner');
  await reject(a, 'roomPolicy', {room, allow:'maybe'}, 'invalid');
  await reject(a, 'roomRemove', {room, id:outsider}, 'room');
  await clear();
  const joined = await enter(b, room, code, 'B');
  assert.deepEqual(find(joined, room).ids.sort(), [a,b].sort());
  assert.equal(find(joined, room).code ?? null, null);
  await notifications([a]);
  await clear();
  await enter(c, room, code, 'C');
  await notifications([a,b]);
  await reject(c, 'joinRoom', {code, room, name:'C'}, 'member');
  assert.equal((await preview(d, code)).count, 3);
  assert.deepEqual(ids(await old(c, 'read')), []);
  assert.deepEqual(ids(await old(a, 'read')), []);
  assert.deepEqual(ids(await old(c, 'read', {peer:a})), []);
  const scoped = await read(c, {peer:a});
  assert.equal(scoped.partial,a);
  assert.equal(scoped.rooms,undefined);
  assert.deepEqual(ids(scoped), [a]);
  assert.deepEqual(ids(await read(c, {peer:friend})), []);
  assert.deepEqual(ids(await read(c, {peer:c})), []);
  assert.equal((await read(c)).members.find(m => m.id===a).weekMinutes, null);
  await ok(a, 'share', study);
  assert.equal((await read(c)).members.find(m => m.id===a).weekMinutes, 559);
  assert.equal((await read(c)).members.find(m => m.id===a).tierUnits, 36000000);
  assert.deepEqual(ids(await read(outsider, {peer:c})), []);
  for (const op of ['roomInvite', 'roomRevoke', 'roomRemove', 'roomPolicy', 'leaveRoom']) {
    await reject(outsider, op, {room, id:b, allow:'false'}, 'room');
  }
  await reject(c, 'roomPolicy', {room, allow:'false'}, 'denied');
  await reject(c, 'roomRemove', {room, id:b}, 'denied');
  assert.equal(find(await read(a),room).code,code);
  console.log('PASS Scoped previews, multi-use joins, legacy isolation, authorization and membership events');

  const guestCode = await renew(b, room);
  assert.notEqual(guestCode, code);
  assert.equal(find(await read(a),room).code, code);
  assert.equal(find(await read(c),room).code ?? null, null);
  await ok(b, 'roomRevoke', {room});
  await reject(d, 'previewRoom', {code:guestCode}, 'code');
  assert.equal((await preview(d, code)).id, room);
  const issued = await renew(b, room);
  const rotated = await renew(b, room);
  await reject(d, 'previewRoom', {code:issued}, 'code');
  assert.equal((await preview(d, rotated)).id, room);
  await clear();
  await ok(a, 'roomPolicy', {room, allow:'false'});
  await notifications([b,c]);
  assert.equal(find(await read(b),room).allowInvites, false);
  await reject(b, 'roomInvite', {room}, 'denied');
  await reject(d, 'joinRoom', {name:'D', code:rotated, room}, 'code');
  assert.equal((await preview(d, code)).id, room);
  await ok(a, 'roomPolicy', {room, allow:'true'});
  await reject(d, 'previewRoom', {code:rotated}, 'code');
  const fresh = await renew(b, room);
  await enter(d, room, fresh, 'D');
  assert.deepEqual(ids(await read(d)), [a,b,c].sort());
  await clear();
  await ok(a, 'roomRemove', {room, id:d});
  await notifications([b,c,d]);
  assert.deepEqual(ids(await read(d)), []);
  await reject(d, 'previewRoom', {code:fresh}, 'code');
  await reject(d, 'previewRoom', {code}, 'code');
  console.log('PASS Per-issuer rotation, invite policy, owner-only removal and revoked-code isolation');

  const another = await make(c, 'C', '모각코');
  await enter(a, another.id, another.code, 'A');
  await enter(b, another.id, another.code, 'B');
  const third = await make(a, 'A', '취준 모임');
  await enter(b, third.id, third.code, 'B');
  assert.equal((await read(a)).rooms.length, 3);
  assert.equal((await read(b)).rooms.length, 3);
  assert.equal((await read(c)).rooms.length, 2);
  assert.deepEqual(ids(await read(a)), [b,c].sort());
  assert.deepEqual(ids(await read(c)), [a,b].sort());
  assert.deepEqual(ids(await read(b, {peer:a})), [a]);
  await clear();
  assert.deepEqual(await ok(a, 'update', study), {ack:true});
  await notifications([b,c], a);
  await clear();
  await ok(a,'update',{...study, studying:'false',runMinutes:'0'});
  await notifications([b,c], a);
  assert.equal((await read(c, {peer:a})).members[0].state, 'rest');
  await clear();
  await ok(a,'rename',{name:'Alex'});
  await notifications([b,c]);
  assert.equal((await read(c)).members.find(m=>m.id===a).name,'Alex');
  await ok(b,'leaveRoom',{room:third.id});
  await reject(a,'remove',{id:b},'invalid');
  assert.deepEqual((await read(a)).direct,[]);
  assert.deepEqual(ids(await read(b)), [a,c].sort());
  assert.deepEqual(ids(await old(b,'read')), []);
  const leaveCode = await renew(b, room);
  const ownerCode = await renew(a, room);
  await clear();
  await ok(b,'leaveRoom',{room});
  await notifications([a,c]);
  await reject(d, 'previewRoom', {code:leaveCode}, 'code');
  assert.equal((await preview(d, ownerCode)).id, room);
  assert.deepEqual(ids(await read(b)), [a,c].sort());
  await ok(b,'leaveRoom',{room:another.id});
  assert.deepEqual(ids(await read(b)), []);
  assert.deepEqual(ids(await read(b,{peer:a})), []);
  assert.deepEqual(ids(await read(a)), [c]);
  await ok(a, 'leaveRoom', {room:another.id});
  assert.deepEqual(ids(await read(a)), [c]);
  await ok(c, 'leaveRoom', {room});
  assert.deepEqual(ids(await read(a)), []);
  assert.deepEqual(ids(await read(c)), []);
  assert.deepEqual(ids(await old(friend, 'read')), [legacyPeer]);
  assert.equal(await scalar('select count(*)::int from meter_private.pairs'),3);
  console.log('PASS Distinct people and alerts across shared rooms, no reconnection on voluntary departure');

  const solo = await make(host,'Host','테스트방');
  assert.deepEqual(ids(await read(host)), []);
  await query("update meter_private.room_members set expires=now()-interval '1 minute' where room_id=$1", [solo.id]);
  assert.equal(find(await read(host),solo.id).code,null);
  await reject(outsider, 'previewRoom', {code:solo.code}, 'code');
  await reject(outsider, 'joinRoom', {name:'Visitor',room:solo.id,code:solo.code}, 'code');
  const replacement = await renew(host,solo.id);
  for (let n=0;n<8;n++) await reject(limited, 'previewRoom', {code:'NO-CODE'}, 'code');
  await reject(limited, 'previewRoom', {code:replacement}, 'rate');
  await reject(limited, 'joinRoom', {name:'Visitor',room:solo.id,code:replacement}, 'rate');
  await query("update meter_private.room_checks set window_start=now()-interval '11 minutes' where profile=$1", [limited]);
  assert.equal((await preview(limited,replacement)).id,solo.id);
  for (const guest of guests.slice(0,9)) await enter(guest,solo.id,replacement,'같은 이름');
  await reject(guests[9], 'previewRoom', {code:replacement}, 'full');
  await reject(guests[9], 'joinRoom', {name:'Full',room:solo.id,code:replacement}, 'full');
  assert.equal(ids(await read(host)).length,9);
  assert.equal(find(await read(host),solo.id).ids.length,10);
  await reject(host,'roomInvite',{room:solo.id},'full');
  console.log('PASS 30-minute expiry, preview and join throttling, 10-person capacity independent of display name');

  const prior = await rpc();
  const snap = await read(host);
  await db.exec(upgrade);
  await db.exec(current);
  await db.exec(current);
  await db.exec(upgrade);
  assert.equal(await rpc(), prior);
  assert.deepEqual(await read(host),snap);
  await checkGrants();
  console.log('PASS Repeated schema installs and migration preserve room memberships and grants');
  await clear();
  await ok(host,'forget');
  await notifications(guests.slice(0,9));
  assert.deepEqual((await read(guests[0])).rooms,[]);
  assert.deepEqual(ids(await read(guests[1])),[]);
  console.log('PASS Account deletion propagates once per member and removes the deleted owner’s room');
} finally {
  await db.close();
}
