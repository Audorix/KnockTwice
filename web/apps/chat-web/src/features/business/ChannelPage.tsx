import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, navigate, useLocation } from '../../app/router';
import {
  defaultGuestAccessDays, guestAccessDays, type ChannelDetailResponse, type ChannelMemberResponse, type ChannelVisibility, type GuestInvitationResponse,
  type OrganizationResponse, type TeamResponse, type WorkspaceMemberResponse,
} from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { Field, FormAlert } from '../../shared/components/Field';
import { useAuth } from '../auth/AuthContext';
import { errorMessage } from '../auth/errors';
import { RequireUser } from '../auth/RequireUser';
import { getOrganization, listWorkspaceMembers } from '../organizations/organizationsApi';
import * as api from './businessApi';
import { ChannelMark } from './ChannelMark';

/** One channel: settings, members, teams and, in partner rooms, guests (managers), or just who is in it. */
export function ChannelPage() {
  return (
    <RequireUser>
      <Channel />
    </RequireUser>
  );
}

function Channel() {
  const { t } = useTranslation();
  const { user } = useAuth();
  const { query } = useLocation();
  const channelId = query.get('id') ?? '';
  const [detail, setDetail] = useState<ChannelDetailResponse | null>(null);
  const [organization, setOrganization] = useState<OrganizationResponse | null>(null);
  const [missing, setMissing] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [confirm, confirmDialog] = useConfirm();

  const reload = useCallback(() => {
    api.getChannel(channelId).then(
      (d) => {
        setDetail(d);
        getOrganization(d.channel.organizationId).then(setOrganization, () => setOrganization(null));
      },
      () => setMissing(true),
    );
  }, [channelId]);
  useEffect(reload, [reload]);

  const act = async (action: () => Promise<unknown>) => {
    setError(null);
    try {
      const result = await action();
      if (result && typeof result === 'object' && 'channel' in result) setDetail(result as ChannelDetailResponse);
      else reload();
    } catch (err) {
      setError(err);
    }
  };

  if (missing) {
    return (
      <>
        <FormAlert tone="danger">{t('errors.channel_not_found')}</FormAlert>
        <Link to="/channels">{t('channels.back')}</Link>
      </>
    );
  }
  if (!detail || !user) return <p className="cx-muted">{t('auth.working')}</p>;

  const c = detail.channel;
  const guestsAllowed = organization?.guestsEnabled !== false;
  const host = detail.members.find((m) => m.user.id === c.hostUserId);
  const removeGuest = (member: ChannelMemberResponse) =>
    void confirm({
      title: t('confirm.removeRoomGuest.title', { name: member.user.displayName }),
      text: t('confirm.removeRoomGuest.text'),
      confirmLabel: t('confirm.removeGuest.action'),
    }).then((ok) => { if (ok) void act(() => api.removeChannelMember(c.id, member.user.id)); });

  // Guests of a partner room have their own section.
  const people = c.partnerRoom ? detail.members.filter((m) => m.role !== 'guest') : detail.members;

  const leave = () =>
    void confirm({
      title: t('confirm.leaveChannel.title', { name: c.name }),
      text: t('confirm.leaveChannel.text'),
      confirmLabel: t('confirm.leaveChannel.action'),
    }).then((ok) => { if (ok) void (act(async () => {
      await api.leaveChannel(c.id);
      navigate('/channels');
    })); });

  return (
    <div className="cx-channel-page">
      {confirmDialog}
      <header className="cx-page-header">
        <div className="min-w-0">
          <nav aria-label={t('nav.label')} className="cx-breadcrumb">
            <Link to={`/channels?org=${encodeURIComponent(c.organizationId)}&ws=${encodeURIComponent(c.workspaceId)}`}>{t('channels.title')}</Link>
            <span aria-hidden="true">/</span>
            <span aria-current="page">{c.name}</span>
          </nav>
          <h1 className="cx-page-title mb-1 text-truncate">
            <ChannelMark visibility={c.visibility} /> {c.name}
          </h1>
          <p className="cx-muted mb-0">
            {c.partnerRoom ? t('channels.partnerRoom') : t(`channels.visibility.${c.visibility}`)} · {c.workspaceName}
          </p>
          {c.partnerRoom && (
            <p className="cx-muted mb-0">{host ? t('channels.hostedBy', { name: host.user.displayName }) : t('channels.noHost')}</p>
          )}
        </div>
        <div className="d-flex gap-2 flex-wrap">
          {c.joined ? (
            <>
              <button type="button" className="btn btn-outline-danger" onClick={leave}>{t('channels.leave')}</button>
              <button type="button" className="btn btn-primary" onClick={() => navigate(`/conversations?id=${encodeURIComponent(c.id)}`)}>{t('channels.open')}</button>
            </>
          ) : (
            <button type="button" className="btn btn-primary" onClick={() => void act(() => api.joinChannel(c.id))}>{t('channels.join')}</button>
          )}
        </div>
      </header>
      {c.description && <p>{c.description}</p>}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}

      {c.canManage && <ChannelSettings detail={detail} onSaved={setDetail} />}

      <section className="cx-card mt-3" aria-labelledby="channel-members-title">
        <h2 id="channel-members-title" className="cx-card-title">{t('channels.members', { count: people.length })}</h2>
        <ul className="list-unstyled cx-session-list mb-0">
          {people.map((m) => (
            <li key={m.user.id} className="cx-session">
              <span>
                {m.user.displayName} <span className="cx-meta">· {t(`channels.roles.${m.role}`)}</span>
                {c.hostUserId === m.user.id && <span className="cx-tag is-accent ms-1">{t('channels.host')}</span>}
              </span>
              {c.canManage && (m.user.id !== user.id || (c.partnerRoom && c.hostUserId !== m.user.id)) && (
                <span className="d-flex gap-2">
                  {c.partnerRoom && c.hostUserId !== m.user.id && m.role !== 'guest' && (
                    <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={t('channels.makeHostNamed', { name: m.user.displayName })}
                      onClick={() => void act(() => api.setPartnerRoomHost(c.id, m.user.id))}>
                      {t('channels.makeHost')}
                    </button>
                  )}
                  {m.user.id !== user.id && m.role !== 'guest' && c.hostUserId !== m.user.id && (
                    <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void act(() => api.setChannelManager(c.id, m.user.id, m.role !== 'manager'))}>
                      {m.role === 'manager' ? t('channels.makeMember') : t('channels.makeManager')}
                    </button>
                  )}
                  {m.user.id !== user.id && (
                    <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={t('channels.removeNamed', { name: m.user.displayName })}
                      onClick={() => void act(() => api.removeChannelMember(c.id, m.user.id))}>
                      {t('contacts.remove')}
                    </button>
                  )}
                </span>
              )}
            </li>
          ))}
        </ul>
        {c.canManage && <AddMembers detail={detail} onAdded={setDetail} />}
      </section>

      {c.partnerRoom && <RoomGuests detail={detail} canInvite={c.canManage && guestsAllowed && !c.archivedAtUtc} onRemove={removeGuest} onChange={setDetail} />}
    </div>
  );
}

function ChannelSettings({ detail, onSaved }: { detail: ChannelDetailResponse; onSaved: (d: ChannelDetailResponse) => void }) {
  const { t } = useTranslation();
  const c = detail.channel;
  const [name, setName] = useState(c.name);
  const [description, setDescription] = useState(c.description ?? '');
  const [visibility, setVisibility] = useState<ChannelVisibility>(c.visibility);
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    setSaved(false);
    try {
      onSaved(await api.updateChannel(c.id, { name: name.trim(), description, visibility }));
      setSaved(true);
    } catch (err) {
      setError(err);
    }
  };

  return (
    <section className="cx-card" aria-labelledby="channel-settings-title">
      <h2 id="channel-settings-title" className="cx-card-title">{t('channels.settings')}</h2>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t('widgets.saved')}</FormAlert>}
      <form onSubmit={(e) => void submit(e)} noValidate>
        <Field label={t('channels.name')} maxLength={80} value={name} onChange={(e) => setName(e.target.value)} />
        <Field label={t('channels.description')} maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} />
        {c.partnerRoom ? (
          <p className="cx-muted">{t('channels.partnerRoomPrivate')}</p>
        ) : (
          <div className="mb-3">
            <label htmlFor="channel-visibility" className="form-label">{t('channels.visibilityLabel')}</label>
            <select id="channel-visibility" className="form-select w-auto" value={visibility} onChange={(e) => setVisibility(e.target.value as ChannelVisibility)}>
              <option value="public">{t('channels.visibility.public')}</option>
              <option value="private">{t('channels.visibility.private')}</option>
            </select>
          </div>
        )}
        <button type="submit" className="btn btn-primary" disabled={!name.trim()}>{t('account.save')}</button>
      </form>
    </section>
  );
}

function AddMembers({ detail, onAdded }: { detail: ChannelDetailResponse; onAdded: (d: ChannelDetailResponse) => void }) {
  const { t } = useTranslation();
  const c = detail.channel;
  const [people, setPeople] = useState<WorkspaceMemberResponse[]>([]);
  const [teams, setTeams] = useState<TeamResponse[]>([]);
  const [userId, setUserId] = useState('');
  const [teamId, setTeamId] = useState('');
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    listWorkspaceMembers(c.organizationId, c.workspaceId).then(setPeople, () => setPeople([]));
    api.listTeams(c.organizationId, c.workspaceId).then(setTeams, () => setTeams([]));
  }, [c.organizationId, c.workspaceId]);

  const candidates = people.filter((p) => !detail.members.some((m) => m.user.id === p.user.id));
  const unlinked = teams.filter((team) => !c.teams.some((l) => l.id === team.id));

  const add = async (body: { userIds?: string[]; teamIds?: string[] }) => {
    setError(null);
    try {
      onAdded(await api.addChannelMembers(c.id, body));
      setUserId('');
      setTeamId('');
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="cx-subpanel mt-3">
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="d-flex flex-wrap gap-3">
        <form className="cx-inline-form" onSubmit={(e) => { e.preventDefault(); void add({ userIds: [userId] }); }}>
          <div className="mb-3">
            <label htmlFor="channel-add-person" className="form-label">{t('channels.addPerson')}</label>
            <select id="channel-add-person" className="form-select" value={userId} onChange={(e) => setUserId(e.target.value)}>
              <option value="">{t('organizations.chooseMember')}</option>
              {candidates.map((p) => <option key={p.user.id} value={p.user.id}>{p.user.displayName}</option>)}
            </select>
          </div>
          <button type="submit" className="btn btn-outline-primary" disabled={!userId}>{t('contacts.add')}</button>
        </form>
        <form className="cx-inline-form" onSubmit={(e) => { e.preventDefault(); void add({ teamIds: [teamId] }); }}>
          <div className="mb-3">
            <label htmlFor="channel-add-team" className="form-label">{t('channels.addTeam')}</label>
            <select id="channel-add-team" className="form-select" value={teamId} onChange={(e) => setTeamId(e.target.value)}>
              <option value="">{t('channels.chooseTeam')}</option>
              {unlinked.map((team) => <option key={team.id} value={team.id}>{team.name}</option>)}
            </select>
          </div>
          <button type="submit" className="btn btn-outline-primary" disabled={!teamId}>{t('channels.link')}</button>
        </form>
      </div>
      {c.teams.length > 0 && (
        <>
          <h3 className="h6">{t('channels.linkedTeams')}</h3>
          <p className="cx-meta">{t('channels.linkedTeamsHint')}</p>
          <ul className="list-unstyled cx-session-list mb-0">
            {c.teams.map((team) => (
              <li key={team.id} className="cx-session">
                <span>{team.name}</span>
                <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void api.unlinkTeam(c.id, team.id).then(onAdded, setError)}>
                  {t('channels.unlink')}
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}

/**
 * Guests of a partner room (Phase 76): who is in and until when, open invitations, and what guests
 * can see. Managers let guests in, extend them and take them out; everyone else sees who they are.
 */
function RoomGuests({ detail, canInvite, onRemove, onChange }: {
  detail: ChannelDetailResponse;
  canInvite: boolean;
  onRemove: (member: ChannelMemberResponse) => void;
  onChange: (d: ChannelDetailResponse) => void;
}) {
  const { t, i18n } = useTranslation();
  const c = detail.channel;
  const guests = detail.members.filter((m) => m.role === 'guest');
  const [invitations, setInvitations] = useState<GuestInvitationResponse[]>([]);
  const [email, setEmail] = useState('');
  const [days, setDays] = useState<number>(defaultGuestAccessDays);
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const date = (value: string) => new Date(value).toLocaleDateString(i18n.language);

  const reload = useCallback(() => {
    if (c.canManage) api.listRoomInvitations(c.id).then(setInvitations, () => setInvitations([]));
  }, [c.id, c.canManage]);
  useEffect(reload, [reload]);

  const run = async (action: () => Promise<unknown>, done?: string) => {
    setError(null);
    setNotice(null);
    try {
      await action();
      setNotice(done ?? null);
    } catch (err) {
      setError(err);
    }
  };

  const invite = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      await api.inviteGuest(c.organizationId, c.id, email.trim(), days);
      setEmail('');
      reload();
    }, t('organizations.invited'));
  };

  const extend = (guest: ChannelMemberResponse, value: number) =>
    void run(async () => onChange(await api.setGuestAccess(c.id, guest.user.id, value)), t('channels.accessChanged', { name: guest.user.displayName }));

  return (
    <section className="cx-card mt-3" aria-labelledby="room-guests-title">
      <h2 id="room-guests-title" className="cx-card-title">{t('channels.guestsTitle')}</h2>
      <p className="cx-muted mb-1">{t('channels.guestsSee')}</p>
      <p className="cx-muted">{t('channels.guestsDoNotSee')}</p>
      {notice && <FormAlert tone="success">{notice}</FormAlert>}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {guests.length === 0 ? (
        <p className="cx-muted">{t('business.noGuests')}</p>
      ) : (
        <ul className="list-unstyled cx-session-list">
          {guests.map((g) => (
            <li key={g.user.id} className="cx-session">
              <span>
                {g.user.displayName}
                {g.accessExpiresAtUtc && <span className="cx-meta d-block">{t('business.guestAccessExpires', { date: date(g.accessExpiresAtUtc) })}</span>}
              </span>
              {c.canManage && (
                <span className="d-flex gap-2">
                  <select className="form-select form-select-sm w-auto" value="" aria-label={t('channels.changeAccessNamed', { name: g.user.displayName })}
                    onChange={(e) => extend(g, Number(e.target.value))}>
                    <option value="" disabled>{t('channels.changeAccess')}</option>
                    {guestAccessDays.map((d) => <option key={d} value={d}>{t('channels.daysFromNow', { count: d })}</option>)}
                  </select>
                  <button type="button" className="btn btn-sm btn-outline-danger" aria-label={t('channels.removeNamed', { name: g.user.displayName })} onClick={() => onRemove(g)}>
                    {t('contacts.remove')}
                  </button>
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
      {invitations.length > 0 && (
        <>
          <h3 className="h6">{t('organizations.pendingInvitations')}</h3>
          <ul className="list-unstyled cx-session-list">
            {invitations.map((i) => (
              <li key={i.id} className="cx-session">
                <span className="text-truncate">
                  {i.email} <span className="cx-meta">· {t('channels.accessFor', { count: i.accessDays })}</span>
                  <span className="cx-meta d-block">{t('business.invitationExpires', { date: date(i.expiresAtUtc) })}</span>
                </span>
                <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={t('channels.revokeNamed', { email: i.email })}
                  onClick={() => void run(async () => { await api.revokeGuestInvitation(c.organizationId, i.id); reload(); })}>
                  {t('organizations.revoke')}
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
      {canInvite && (
        <form className="cx-inline-form" onSubmit={invite} noValidate aria-label={t('channels.inviteGuest')}>
          <Field label={t('auth.fields.email')} type="email" value={email} onChange={(e) => setEmail(e.target.value)} className="flex-grow-1" />
          <div className="mb-3">
            <label htmlFor="guest-days" className="form-label">{t('channels.accessTime')}</label>
            <select id="guest-days" className="form-select" value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {guestAccessDays.map((d) => <option key={d} value={d}>{t('channels.days', { count: d })}</option>)}
            </select>
          </div>
          <button type="submit" className="btn btn-primary" disabled={!email.trim()}>{t('channels.inviteGuest')}</button>
        </form>
      )}
    </section>
  );
}
