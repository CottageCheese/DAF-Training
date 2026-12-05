import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { TrainingListComponent } from './training-list.component';
import { TrainingService } from '../training.service';
import { TrainingListViewModel, TakeTrainingViewModel } from '../../../core/models/training.models';

const trainings: TrainingListViewModel[] = [
  { id: 1, title: 'A', description: null, questionCount: 5, attemptCount: 0, createdAt: '' },
  { id: 2, title: 'B', description: 'desc', questionCount: 10, attemptCount: 3, createdAt: '' }
];

const started: TakeTrainingViewModel = {
  attemptId: 99, trainingId: 1, trainingTitle: 'A', totalQuestions: 1, questions: []
};

describe('TrainingListComponent', () => {
  let fixture: ComponentFixture<TrainingListComponent>;
  let component: TrainingListComponent;
  let mockTrainingService: jasmine.SpyObj<TrainingService>;
  let mockRouter: jasmine.SpyObj<Router>;

  beforeEach(async () => {
    mockTrainingService = jasmine.createSpyObj('TrainingService', ['loadTrainings', 'startTraining'], {
      trainings: signal(trainings),
      loading: signal(false),
      error: signal(null)
    });
    mockRouter = jasmine.createSpyObj('Router', ['navigate']);

    await TestBed.configureTestingModule({
      imports: [TrainingListComponent],
      providers: [
        provideRouter([]),
        { provide: TrainingService, useValue: mockTrainingService },
        { provide: Router, useValue: mockRouter }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(TrainingListComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('calls loadTrainings on init', () => {
    expect(mockTrainingService.loadTrainings).toHaveBeenCalled();
  });

  it('starts a training and navigates to take route on success', () => {
    mockTrainingService.startTraining.and.returnValue(of(started));
    component.startTraining(1);
    expect(mockTrainingService.startTraining).toHaveBeenCalledWith(1);
    expect(mockRouter.navigate).toHaveBeenCalledWith(['/trainings', 1, 'take']);
  });

  it('marks startingId while a start request is in flight', () => {
    mockTrainingService.startTraining.and.returnValue(of(started));
    component.startTraining(1);
    expect(component['startingId']()).toBe(1);
  });

  it('clears startingId when start fails', () => {
    mockTrainingService.startTraining.and.returnValue(throwError(() => new Error('boom')));
    component.startTraining(2);
    expect(component['startingId']()).toBeNull();
    expect(mockRouter.navigate).not.toHaveBeenCalled();
  });
});
