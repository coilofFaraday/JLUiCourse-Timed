// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using iCourse.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace iCourse.Services;

public interface IJLUiCourseApi
{
    Task LoginAsync(string username, string password);
    Task StartSelectClassAsync();
    Task ScheduleAsync(DateTimeOffset target, ScheduleOptions? options = null);
    void StopSelectClass();
    Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize);
    Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize, string key);
    Task AddToFavoritesAsync(Course course);
    Task SetBatchIdAsync(BatchInfo batch);
}
