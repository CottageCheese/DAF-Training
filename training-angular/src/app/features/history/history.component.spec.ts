import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { HistoryComponent } from './history.component';
import { HistoryService } from './history.service';
import { UserAttemptHistoryViewModel } from '../../core/models/training.models';

const rows: UserAttemptHistoryViewModel[] = [
  { attemptId: 1, trainingTitle: 'Alpha', score: 8, totalQuestions: 10, percentage: 80, grade: 'A', completedAt: '2026-11-01T10:00:00Z' },
  { attemptId: 2, trainingTitle: 'Beta',  score: 5, totalQuestions: 10, percentage: 50, grade: 'B', completedAt: '2026-11-02T10:00:00Z' },
  { attemptId: 3, trainingTitle: 'Gamma', score: 2, totalQuestions: 10, percentage: 20, grade: 'F', completedAt: '2026-11-03T10:00:00Z' }
];

describe('HistoryComponent', () => {
  let fixture: ComponentFixture<HistoryComponent>;
  let component: HistoryComponent;
  let mockHistoryService: jasmine.SpyObj<HistoryService>;

  beforeEach(async () => {
    mockHistoryService = jasmine.createSpyObj('HistoryService', ['loadHistory'], {
      history: signal(rows),
      loading: signal(false)
    });

    await TestBed.configureTestingModule({
      imports: [HistoryComponent],
      providers: [
        provideRouter([]),
        { provide: HistoryService, useValue: mockHistoryService }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(HistoryComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('calls loadHistory on init', () => {
    expect(mockHistoryService.loadHistory).toHaveBeenCalled();
  });

  it('counts passed as percentage >= 50', () => {
    expect(component['passedCount']()).toBe(2);
  });

  it('counts failed as percentage < 50', () => {
    expect(component['failedCount']()).toBe(1);
  });

  it('filters list to passed entries', () => {
    component['filter'].set('passed');
    expect(component['filtered']().map(r => r.attemptId)).toEqual([1, 2]);
  });

  it('filters list to failed entries', () => {
    component['filter'].set('failed');
    expect(component['filtered']().map(r => r.attemptId)).toEqual([3]);
  });

  it('shows all entries by default', () => {
    expect(component['filtered']().length).toBe(3);
  });
});
