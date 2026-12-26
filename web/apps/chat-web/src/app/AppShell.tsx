import { Fragment, lazy, Suspense, useEffect, useRef, useState, type ComponentType, type KeyboardEvent } from 'react';
import { CopyrightNotice } from '../shared/CopyrightNotice';
import { useTranslation } from 'react-i18next';
import { Link, navigate, useLocation } from './router';
import { useAuth } from '../features/auth/AuthContext';
import { LanguageSelector } from '../features/language/LanguageSelector';
import { BrandMark } from '../shared/components/BrandMark';
import { HomePage } from '../features/foundation/HomePage';
import { NotFoundPage } from '../features/foundation/NotFoundPage';
import {
  ForgotPasswordPage,
  RegisterPage,
  ResendConfirmationPage,
  ResetPasswordPage,
  SignInPage,
  VerifyEmailPage,
} from '../features/auth/AuthPages';
import { Avatar } from '../shared/components/Avatar';
import { RealtimeIndicator } from '../features/realtime/RealtimeIndicator';
import { ConversationsPage } from '../features/conversations/ConversationsPage';
import { PrivateChatInvites } from '../features/private/PrivateChatInvites';
import { NotificationToasts, useNotifications } from '../features/notifications/NotificationsContext';
import { NavIcon, type NavIconName } from '../shared/components/NavIcon';
import { listOrganizations } from '../features/organizations/organizationsApi';
import { canAdminister, supportOrganizations } from './navigationRules';
import { currentLanguage, loadTextSections, selectLanguage, supportedLanguages } from '../i18n/i18n';
import { chooseLocalTheme, currentResolvedTheme } from '../shared/theme';

/**
 * Phase 22: pages other than the chat and the sign-in flow are loaded on demand, so the first
 * download stays small (see scripts/check-bundle.mjs for the budget).
 */
const page = <K extends string>(load: () => Promise<Record<K, ComponentType>>, name: K) =>
  lazy(async () => ({ default: (await load())[name] }));
const AccountPage = page(() => import('../features/account/AccountPage'), 'AccountPage');
const ContactsPage = page(() => import('../features/contacts/ContactsPage'), 'ContactsPage');
const OrganizationsPage = page(() => import('../features/organizations/OrganizationsPage'), 'OrganizationsPage');
const OrganizationPage = page(() => import('../features/organizations/OrganizationPage'), 'OrganizationPage');
const PrivateChatPage = page(() => import('../features/private/PrivateChatPage'), 'PrivateChatPage');
const PersonPage = page(() => import('../features/contacts/ContactProfile'), 'PersonPage');
// The administration texts load with the page (they are not in the up-front download).
const AdminPage = page(async () => (await Promise.all([import('../features/admin/AdminPage'), loadTextSections('admin')]))[0], 'AdminPage');
const ChannelsPage = page(() => import('../features/business/ChannelsPage'), 'ChannelsPage');
const ChannelPage = page(() => import('../features/business/ChannelPage'), 'ChannelPage');
const SupportPage = page(() => import('../features/business/SupportPage'), 'SupportPage');
const SearchPage = page(() => import('../features/search/SearchPage'), 'SearchPage');
const DriveConnectedPage = page(() => import('../features/drives/DriveConnectedPage'), 'DriveConnectedPage');
const MentionsPage = page(() => import('../features/mentions/MentionsPage'), 'MentionsPage');

const routes: Record<string, ComponentType> = {
  '/': HomePage,
  '/sign-in': SignInPage,
  '/register': RegisterPage,
  '/forgot-password': ForgotPasswordPage,
  '/resend-confirmation': ResendConfirmationPage,
  '/reset-password': ResetPasswordPage,
  '/verify-email': VerifyEmailPage,
  '/account': AccountPage,
  '/contacts': ContactsPage,
  '/person': PersonPage,
  '/organizations': OrganizationsPage,
  '/organization': OrganizationPage,
  '/conversations': ConversationsPage,
  '/private': PrivateChatPage,
  '/admin': AdminPage,
  '/channels': ChannelsPage,
  '/channel': ChannelPage,
  '/support': SupportPage,
  '/search': SearchPage,
  '/mentions': MentionsPage,
  '/drive-connected': DriveConnectedPage,
};

/**
 * Two layouts (Phase 8, owner decision): signed-out pages keep the identity panel; signed-in
 * users get a chat-first shell with a navigation rail (a bottom tab bar on small screens).
 */
export function AppShell() {
  const { t } = useTranslation();
  const { pathname, query } = useLocation();
  const { user, config } = useAuth();
  const main = useRef<HTMLElement>(null);
  // "/contacts/" is "/contacts" and "/index.html" is "/": the address is corrected, so layouts and the
  // highlighted menu item follow. Any other unknown address says so instead of showing the home page.
  // Leading and trailing slashes are collapsed ("//contacts/" would otherwise read as another host).
  const trimmed = `/${pathname.replace(/^\/+|\/+$/g, '')}`;
  const canonical = trimmed === '/index.html' ? '/' : trimmed;
  useEffect(() => {
    if (canonical !== pathname) navigate(`${canonical}${window.location.search}${window.location.hash}`, { replace: true });
  }, [canonical, pathname]);
  const Page = routes[canonical] ?? NotFoundPage;

  // Move focus to the new page for keyboard and screen-reader users after navigation.
  const firstRender = useRef(true);
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false;
      return;
    }
    // Without scrolling: the signed-out top bar sits above <main> and must stay in view.
    main.current?.focus({ preventScroll: true });
    window.scrollTo?.(0, 0);
  }, [pathname]);

  const skip = (
    <a className="visually-hidden-focusable cx-skip" href="#main">
      {t('app.skipToContent')}
    </a>
  );

  if (user) {
    return (
      <div className={`cx-app${pathname === '/support' ? ' is-support-app' : ''}`}>
        {skip}
        <AppNavigation />
        {/* Full-height chat layout for conversations and an open private chat (not the private chats list or invitation). */}
        <main id="main" ref={main} className={`cx-app-main${pathname === '/conversations' || (pathname === '/private' && query.get('id')) ? ' is-chat' : ''}${pathname === '/support' ? ' is-support' : ''}`} tabIndex={-1}>
          <Suspense fallback={<p className="cx-muted p-3">{t('auth.working')}</p>}>
            <Page />
          </Suspense>
        </main>
        {/* Required by the license unless a branding removal key covers this installation (Administration, Branding). */}
        {!config?.brandingRemoved && <CopyrightNotice className="cx-copyright cx-app-copyright" />}
        <NotificationToasts />
        <PrivateChatInvites />
      </div>
    );
  }

  // Signed-out pages (redesign 2026-11, owner mockups): the brand, then Features or "Back to home",
  // a light/dark switch, the language and the account buttons; the page; a footer.
  const home = pathname === '/';
  return (
    <div className={`cx-shell${home ? ' is-landing' : ' is-auth'}`}>
      {skip}
      <header className="cx-topbar">
        <Link to="/" className="cx-brand text-reset text-decoration-none">
          <BrandMark />
          <span className="cx-brand-text">
            <span className="cx-product">{t('app.name')}</span>
            <span className="cx-brand-by">{t('nav.brandBy')}</span>
          </span>
        </Link>
        <nav className="cx-topnav" aria-label={t('nav.label')}>
          {home ? (
            <a href="#features" className="cx-topnav-link">{t('landing.featuresLink')}</a>
          ) : (
            <Link to="/" className="cx-topnav-link">
              <NavIcon name="back" size={18} />
              {t('landing.backHome')}
            </Link>
          )}
          <ThemeSwitch />
          <LanguageSelector compact />
          {home && (
            <>
              <Link to="/sign-in" className="btn btn-outline-primary">{t('nav.signIn')}</Link>
              <Link to="/register" className="btn btn-primary">{t('nav.register')}</Link>
            </>
          )}
        </nav>
      </header>

      <main id="main" ref={main} className="cx-content" tabIndex={-1}>
        <Suspense fallback={<p className="cx-muted p-3">{t('auth.working')}</p>}>
          <Page />
        </Suspense>
      </main>

      <footer className="cx-site-footer">
        <span className="cx-footer-brand">
          <BrandMark size={30} />
          <strong>{t('landing.footerBrand')}</strong>
        </span>
        <span className="cx-footer-divider" aria-hidden="true" />
        <p className="cx-footnote mb-0">{t('landing.footerTagline')}</p>
        <span className="cx-footer-spacer" />
        <span className="cx-footer-languages" role="group" aria-label={t('language.label')}>
          {supportedLanguages.map((language, index) => (
            <Fragment key={language}>
              {index > 0 && <span aria-hidden="true">/</span>}
              <button type="button" className="btn btn-link p-0" lang={language} aria-pressed={currentLanguage() === language}
                onClick={() => void selectLanguage(language)}>
                {t(`language.${language}`)}
              </button>
            </Fragment>
          ))}
        </span>
        <span className="cx-footer-divider" aria-hidden="true" />
        <span className="cx-footnote">{t('landing.licenseShort')}</span>
        {!config?.brandingRemoved && <CopyrightNotice />}
      </footer>
    </div>
  );
}

/** Light/dark for signed-out visitors, remembered in this browser (redesign 2026-11). */
function ThemeSwitch() {
  const { t } = useTranslation();
  const [theme, setTheme] = useState(currentResolvedTheme);
  const choose = (value: 'light' | 'dark') => {
    chooseLocalTheme(value);
    setTheme(value);
  };
  return (
    <span className="cx-theme-switch" role="group" aria-label={t('landing.theme')}>
      {(['light', 'dark'] as const).map((value) => (
        <button key={value} type="button" className={theme === value ? 'is-active' : undefined} aria-pressed={theme === value}
          onClick={() => choose(value)} title={t(`preferences.themes.${value}`)}>
          <NavIcon name={value === 'light' ? 'sun' : 'moon'} size={18} />
          <span className="visually-hidden">{t(`preferences.themes.${value}`)}</span>
        </button>
      ))}
    </span>
  );
}

/** Whether the user works a support inbox anywhere (support agent, or organization owner/administrator). */
function useSupportDesk(userId: string | undefined): boolean {
  const { pathname } = useLocation();
  const [desk, setDesk] = useState(false);
  useEffect(() => {
    if (!userId) return;
    let cancelled = false;
    // Re-checked when moving between pages, so a newly granted role shows up without a reload.
    listOrganizations().then((all) => !cancelled && setDesk(supportOrganizations(all).length > 0), () => undefined);
    return () => {
      cancelled = true;
    };
  }, [userId, pathname]);
  return desk;
}

/**
 * Phones only: "More" (three dots) at the end of the tab bar opens Support, Private and Admin, so
 * the bar keeps room for the everyday pages. Its badge adds up theirs (private chat invitations).
 */
function MoreMenu({ items }: { items: { to: string; label: string; icon: NavIconName; active: boolean; badge?: number; badgeLabel?: string }[] }) {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const badge = items.reduce((sum, item) => sum + (item.badge ?? 0), 0);
  const active = items.some((item) => item.active);

  useEffect(() => setOpen(false), [pathname]);
  useEffect(() => {
    if (!open) return;
    const close = (event: MouseEvent) => {
      if (box.current && !box.current.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', close);
    box.current?.querySelector<HTMLAnchorElement>('[role="menuitem"]')?.focus();
    return () => document.removeEventListener('mousedown', close);
  }, [open]);

  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape' && open) {
      setOpen(false);
      trigger.current?.focus();
    } else if (open && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) {
      event.preventDefault();
      const entries = Array.from(box.current?.querySelectorAll<HTMLAnchorElement>('[role="menuitem"]') ?? []);
      const index = entries.indexOf(document.activeElement as HTMLAnchorElement);
      entries[(index + (event.key === 'ArrowDown' ? 1 : -1) + entries.length) % entries.length]?.focus();
    }
  };

  return (
    <div className="cx-rail-more" ref={box} onKeyDown={onKey}>
      <button ref={trigger} type="button" className={`cx-rail-link${active ? ' is-active' : ''}`} aria-haspopup="menu" aria-expanded={open}
        aria-label={t('nav.moreLabel')} onClick={() => setOpen((o) => !o)}>
        <span className="cx-rail-icon">
          <NavIcon name="dots" />
          {badge > 0 && <span className="cx-rail-badge" aria-hidden="true">{badge > 99 ? '99+' : badge}</span>}
        </span>
        <span className="cx-rail-label">{t('nav.more')}</span>
      </button>
      {open && (
        <div className="cx-menu cx-rail-more-menu" role="menu" aria-label={t('nav.moreLabel')}>
          {items.map((item) => (
            <Link key={item.to} to={item.to} role="menuitem" className={`cx-menu-item${item.active ? ' is-active' : ''}`}
              aria-current={item.active ? 'page' : undefined}>
              <NavIcon name={item.icon} size={20} />
              <span className="flex-grow-1">{item.label}</span>
              {item.badge ? <span className="cx-rail-badge is-inline" aria-label={item.badgeLabel}>{item.badge > 99 ? '99+' : item.badge}</span> : null}
            </Link>
          ))}
        </div>
      )}
    </div>
  );
}

/** The signed-in navigation: a rail on wide screens, a bottom tab bar on phones. */
function AppNavigation() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const { user, signOut } = useAuth();
  const { unread, invitations, contactRequests, mentions, dueReminders } = useNotifications();
  const activity = mentions + dueReminders;
  const supportDesk = useSupportDesk(user?.id);
  if (!user) return null;

  // `more`: on phones these sit behind the "More" button instead of in the tab bar (owner request 2026-11-24).
  type Item = { to: string; label: string; icon: NavIconName; active: boolean; badge?: number; badgeLabel?: string; more?: boolean };
  const communicate: Item[] = [
    { to: '/', label: t('nav.homeItem'), icon: 'home', active: pathname === '/' },
    { to: '/conversations', label: t('nav.chats'), icon: 'chats', active: pathname === '/conversations', badge: unread, badgeLabel: t('notifications.unread', { count: unread }) },
    { to: '/mentions', label: t('nav.mentions'), icon: 'at', active: pathname === '/mentions', badge: activity, badgeLabel: t('notifications.activity', { count: activity }) },
    { to: '/search', label: t('nav.search'), icon: 'search', active: pathname === '/search' },
    { to: '/channels', label: t('nav.channels'), icon: 'hash', active: pathname === '/channels' || pathname === '/channel' },
    ...(supportDesk ? [{ to: '/support', label: t('nav.support'), icon: 'headset' as const, active: pathname === '/support', more: true }] : []),
    { to: '/private', label: t('nav.private'), icon: 'lock', active: pathname === '/private', badge: invitations, badgeLabel: t('notifications.invitations', { count: invitations }), more: true },
  ];
  const workspace: Item[] = [
    { to: '/contacts', label: t('nav.contacts'), icon: 'people', active: pathname === '/contacts', badge: contactRequests, badgeLabel: t('notifications.contactRequests', { count: contactRequests }) },
    { to: '/organizations', label: t('nav.organizations'), icon: 'building', active: pathname === '/organizations' || pathname === '/organization' },
    ...(canAdminister(user.permissions) ? [{ to: '/admin', label: t('nav.admin'), icon: 'shield' as const, active: pathname === '/admin', more: true }] : []),
  ];
  const more = [...communicate, ...workspace].filter((item) => item.more);

  const renderItem = (item: Item) => (
    // Home stays out of the phone tab bar (the brand mark leads home there); `more` items go behind "More".
    <li key={item.to} className={item.icon === 'home' ? 'cx-rail-home' : item.more ? 'cx-rail-in-more' : undefined}>
      <Link to={item.to} className={`cx-rail-link${item.icon === 'lock' ? ' is-private' : ''}`} aria-current={item.active ? 'page' : undefined}>
        <span className="cx-rail-icon">
          <NavIcon name={item.icon} />
          {item.badge ? (
            <span className="cx-rail-badge" aria-label={item.badgeLabel}>
              {item.badge > 99 ? '99+' : item.badge}
            </span>
          ) : null}
        </span>
        <span className="cx-rail-label">{item.label}</span>
      </Link>
    </li>
  );

  // Redesign 2026-11: a labelled sidebar on wide screens (brand, the communication pages, a
  // Workspace section and the signed-in person at the bottom), an icon rail in between, and a
  // bottom tab bar on phones — all from this one markup.
  return (
    <nav className="cx-rail" aria-label={t('nav.label')}>
      <Link to="/" className="cx-rail-brand" aria-current={pathname === '/' ? 'page' : undefined} title={t('nav.home')}>
        <BrandMark />
        <span className="cx-rail-brand-text" aria-hidden="true">
          <span className="cx-rail-brand-name">{t('nav.brandName')}</span>
          <span className="cx-rail-brand-by">{t('nav.brandBy')}</span>
        </span>
        <span className="visually-hidden">{t('nav.home')}</span>
      </Link>
      <ul className="cx-rail-items list-unstyled">{communicate.map(renderItem)}</ul>
      <p className="cx-rail-section" aria-hidden="true">{t('nav.workspace')}</p>
      <ul className="cx-rail-items list-unstyled" aria-label={t('nav.workspace')}>{workspace.map(renderItem)}</ul>
      {more.length > 0 && <MoreMenu items={more} />}
      {/* The profile link, and beside it Sign out (wide screens only; phones sign out from My profile). */}
      <div className="cx-rail-account">
        <Link to="/account" className="cx-rail-user" aria-current={pathname === '/account' ? 'page' : undefined}>
          <Avatar user={user} size="sm" />
          <span className="cx-rail-user-text">
            <span className="cx-rail-user-name">{user.displayName}</span>
            <RealtimeIndicator />
          </span>
          <span className="cx-rail-user-settings">
            <NavIcon name="settings" size={20} />
          </span>
          <span className="cx-rail-label cx-rail-user-label">{t('nav.profile')}</span>
        </Link>
        <button type="button" className="cx-tool cx-rail-signout" title={t('nav.signOut')}
          onClick={() => void signOut().then(() => navigate('/', { replace: true }))}>
          <NavIcon name="leave" size={20} />
          <span className="visually-hidden">{t('nav.signOut')}</span>
        </button>
      </div>
    </nav>
  );
}
