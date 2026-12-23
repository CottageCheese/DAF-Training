import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { NavbarComponent } from './navbar.component';
import { AuthService } from '../../../core/auth/auth.service';
import { AuthUser } from '../../../core/models/auth.models';
import { HealthService } from '../../../core/health.service';

function configure(user: AuthUser | null) {
  const mockAuthService = jasmine.createSpyObj('AuthService', ['logout'], {
    isLoggedIn: signal(user !== null),
    currentUser: signal(user)
  });
  const mockHealthService = {
    status: signal<'Healthy' | 'Degraded' | 'Unhealthy' | 'Unknown'>('Healthy'),
    refresh: () => Promise.resolve()
  };

  return TestBed.configureTestingModule({
    imports: [NavbarComponent],
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: mockAuthService },
      { provide: HealthService, useValue: mockHealthService }
    ]
  }).compileComponents().then(() => ({ mockAuthService, mockHealthService }));
}

describe('NavbarComponent', () => {
  let fixture: ComponentFixture<NavbarComponent>;
  let component: NavbarComponent;

  describe('signed-out', () => {
    beforeEach(async () => {
      await configure(null);
      fixture = TestBed.createComponent(NavbarComponent);
      component = fixture.componentInstance;
      fixture.detectChanges();
    });

    it('renders sign-in / register links', () => {
      const html = (fixture.nativeElement as HTMLElement).innerHTML;
      expect(html).toContain('Sign in');
      expect(html).toContain('Register');
    });

    it('hides primary auth-gated nav links', () => {
      const html = (fixture.nativeElement as HTMLElement).innerHTML;
      expect(html).not.toContain('>Trainings<');
      expect(html).not.toContain('>History<');
    });

    it('monogram falls back to ?', () => {
      expect(component.monogram()).toBe('?');
    });
  });

  describe('signed-in', () => {
    const user: AuthUser = { email: 'u@x', displayName: 'Dave' };
    let mockAuthService: jasmine.SpyObj<AuthService>;

    beforeEach(async () => {
      ({ mockAuthService } = await configure(user));
      fixture = TestBed.createComponent(NavbarComponent);
      component = fixture.componentInstance;
      fixture.detectChanges();
    });

    it('renders Trainings and History links', () => {
      const html = (fixture.nativeElement as HTMLElement).innerHTML;
      expect(html).toContain('Trainings');
      expect(html).toContain('History');
    });

    it('monogram is first letter upper-cased', () => {
      expect(component.monogram()).toBe('D');
    });

    it('sign-out triggers AuthService.logout', () => {
      const btn = (fixture.nativeElement as HTMLElement)
        .querySelector('button.topbar-link') as HTMLButtonElement;
      btn.click();
      expect(mockAuthService.logout).toHaveBeenCalled();
    });
  });

  describe('theme toggle', () => {
    beforeEach(async () => {
      document.documentElement.setAttribute('data-theme', 'dark');
      await configure(null);
      fixture = TestBed.createComponent(NavbarComponent);
      component = fixture.componentInstance;
      fixture.detectChanges();
    });

    it('flips between dark and light', () => {
      expect(component.theme()).toBe('dark');
      component.toggleTheme();
      expect(component.theme()).toBe('light');
      expect(document.documentElement.getAttribute('data-theme')).toBe('light');
    });
  });
});
